using System;
using System.Runtime.ExceptionServices;
using System.Security;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace TiaMcpServer.Siemens
{
    /// <summary>
    /// Gestiona un único hilo STA con un bucle real de mensajes de Windows
    /// (<see cref="Dispatcher.Run"/>). Todas las llamadas COM de Siemens.Engineering
    /// (TIA Portal Openness) se ejecutan en el mismo apartamento, y el hilo puede
    /// procesar mensajes mientras espera las llamadas de retorno entre procesos
    /// que envía TIA Portal durante las operaciones de creación.
    ///
    /// Openness exige que el hilo llamante pertenezca a un apartamento de un solo hilo (STA).
    /// Además, operaciones como <c>Project.Devices.CreateWithItem</c>
    /// resuelven el catálogo de hardware o HSP y esperan internamente una
    /// llamada de retorno del proceso de TIA Portal.
    /// Esta llega a través de la cola de mensajes de Windows del hilo STA.
    /// Por tanto, el hilo debe procesar mensajes durante la espera;
    /// de lo contrario, Openness aborta por una operación entre hilos no válida
    /// dentro del STA.
    ///
    /// La implementación anterior usaba una cola <c>BlockingCollection</c> en un
    /// hilo STA, pero no procesaba mensajes. Funcionaban las lecturas y las creaciones
    /// locales sencillas, como <c>TiaPortal.Projects.Create</c>, pero
    /// <c>CreateWithItem</c> fallaba siempre con el error de acceso entre hilos.
    /// <see cref="Dispatcher.Run"/> proporciona el bucle de mensajes que necesita
    /// Openness y <see cref="Dispatcher.Invoke"/> ejecuta el trabajo
    /// de forma síncrona en ese hilo STA.
    ///
    /// Uso: serializar todos los accesos a Openness mediante <see cref="Run{T}"/> /
    /// <see cref="RunAsync{T}"/>. La instancia TiaPortal se crea y se utiliza
    /// exclusivamente en este hilo para mantener el mismo apartamento.
    /// </summary>
    public sealed class StaExecutor : IDisposable
    {
        private readonly Thread _thread;
        private readonly Dispatcher _dispatcher;
        private readonly ManualResetEventSlim _ready = new ManualResetEventSlim(false);
        private bool _disposed;

        public StaExecutor()
        {
            Dispatcher? captured = null;
            _thread = new Thread(() =>
            {
                // Crea el Dispatcher asociado a este hilo STA e inicia el bucle de mensajes.
                // Dispatcher.CurrentDispatcher devuelve el del hilo llamante
                // y lo crea si no existe.
                captured = Dispatcher.CurrentDispatcher;
                _ready.Set();
                Dispatcher.Run();
            })
            {
                IsBackground = true,
                Name = "PortalSta"
            };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            // Espera a que el hilo STA haya creado su Dispatcher;
            // de lo contrario, la primera llamada a Run() podría usar una referencia nula.
            _ready.Wait();
            _dispatcher = captured!;
        }

        /// <summary>Ejecuta <paramref name="func"/> en el hilo STA y bloquea al llamante hasta que termine.</summary>
        [HandleProcessCorruptedStateExceptions]
        [SecurityCritical]
        public T Run<T>(Func<T> func)
        {
            if (Thread.CurrentThread == _thread)
            {
                try { return func(); }
                catch { throw; }
            }

            // CRÍTICO: el delegado ejecutado mediante Dispatcher.Invoke nunca debe propagar excepciones.
            // Durante llamadas COM entre procesos, como ImportFromDocuments, TIA procesa mensajes
            // anidados en este hilo STA. Una excepción que salga del delegado puede eludir por completo
            // el retorno de Invoke: se observó una TargetInvocationException en la raíz del hilo
            // a través del enlace WndProc, que terminaba el proceso aunque Run pudiera capturarla.
            // Guardar la excepción evita que atraviese el mecanismo de Dispatcher;
            // después se vuelve a lanzar desde el hilo llamante.
            var holder = new RunHolder<T>();
            _dispatcher.Invoke((Action)(() => RunSafe(func, holder)));
            return RethrowCaptured(holder);
        }

        /// <summary>Ejecuta <paramref name="action"/> en el hilo STA y bloquea al llamante hasta que termine.</summary>
        [HandleProcessCorruptedStateExceptions]
        [SecurityCritical]
        public void Run(Action action)
        {
            if (Thread.CurrentThread == _thread) { action(); return; }
            var holder = new RunHolder<object>();
            _dispatcher.Invoke((Action)(() => RunSafe<object>(() => { action(); return null; }, holder)));
            RethrowCaptured(holder);
        }

        private sealed class RunHolder<T>
        {
            public T? Value;
            public Exception? Error;
        }

        /// <summary>
        /// Ejecuta func en el hilo STA y guarda todas las excepciones, incluidas las de estado dañado
        /// gracias al atributo HPCSE de este método.
        /// Nunca propaga excepciones a través del mecanismo de mensajes de Dispatcher.
        /// Debe ser un método normal: [HandleProcessCorruptedStateExceptions] no puede aplicarse
        /// a los métodos que genera el compilador para expresiones lambda.
        /// </summary>
        [HandleProcessCorruptedStateExceptions]
        [SecurityCritical]
        private static void RunSafe<T>(Func<T> func, RunHolder<T> holder)
        {
            try { holder.Value = func(); }
            catch (Exception ex) { holder.Error = ex; }
        }

        /// <summary>
        /// Vuelve a lanzar en el hilo llamante una excepción capturada en el hilo STA sin acceder
        /// a un RCW posiblemente invalidado. PortalException / McpException tienen un ToString() seguro
        /// y se relanzan sin cambios, conservando la pila mediante ExceptionDispatchInfo.
        /// Las excepciones externas, incluidas las de estado dañado de RCW invalidados, se envuelven
        /// en una PortalException segura con el tipo, el mensaje y un nivel de excepción interna.
        /// </summary>
        [HandleProcessCorruptedStateExceptions]
        [SecurityCritical]
        private static T RethrowCaptured<T>(RunHolder<T> holder)
        {
            var ex = holder.Error;
            if (ex == null) return holder.Value!;
            if (ex is PortalException || ex is global::ModelContextProtocol.McpException)
            {
                ExceptionDispatchInfo.Capture(ex).Throw();
            }
            // Conservar solo el nombre del tipo elimina el diagnóstico: no permite saber qué operación falló ni la causa interna.
            // Incluye el tipo, el mensaje y un nivel de excepción interna.
            var detail = $"{ex.GetType().Name}: {ex.Message}";
            if (ex.InnerException != null)
            {
                detail += $" | interna: {ex.InnerException.GetType().Name}: {ex.InnerException.Message}";
            }
            throw new PortalException(PortalErrorCode.OpennessError,
                $"La operación de Openness falló en el hilo STA: {detail}", null, ex);
        }

        /// <summary>Indica si el llamante ya se está ejecutando en el hilo PortalSta.</summary>
        public bool IsStaThread => Thread.CurrentThread == _thread;

        public Task<T> RunAsync<T>(Func<T> func) => Task.Run(() => Run(func));
        public Task RunAsync(Action action) => Task.Run(() => Run(action));

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _dispatcher.InvokeShutdown(); } catch { /* El cierre se intenta sin propagar errores. */ }
            try { _thread.Join(2000); } catch { /* La espera se intenta sin propagar errores. */ }
        }
    }
}
