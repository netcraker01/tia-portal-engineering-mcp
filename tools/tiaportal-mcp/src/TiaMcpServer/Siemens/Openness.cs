using Siemens.Collaboration.Net;
using System.Threading.Tasks;

namespace TiaMcpServer.Siemens
{
    public static class Openness
    {
        public static int TiaMajorVersion { get; private set; }

        public static void Initialize(int? tiaMajorVersion = 21)
        {
            // con paquetes NuGet:
            // 2.1 paquete NuGet: Siemens.Collaboration.Net.TiaPortal.Openness.Resolver
            //     y variable de entorno de usuario: TiaPortalLocation=C:\Program Files\Siemens\Automation\Portal V20
            // 2.2 paquete NuGet: Siemens.Collaboration.Net.TiaPortal.Packages.Openness
            // 2.3 Api.Global.Openness().Initialize(tiaMajorVersion: 20); // versión fija 20

            TiaMajorVersion = tiaMajorVersion ?? 21; // Usa TIA Portal V21 de forma predeterminada si no se especifica

            // Inicializa la API de Openness con la versión principal de TIA Portal especificada
            Api.Global.Openness().Initialize(tiaMajorVersion: tiaMajorVersion);
        }

        // Comprobación pura: NO añade al usuario ni muestra UAC. Úsala para diagnósticos de solo lectura.
        public static bool IsUserInGroupNoFix()
        {
            return Api.Global.Openness().IsUserInGroup();
        }

        // Si es false (--no-auto-join-group), IsUserInGroup solo comprueba la pertenencia y NO
        // modifica en silencio la pertenencia a grupos de Windows. El valor predeterminado true conserva la incorporación automática
        // anterior, de modo que las instalaciones existentes de un solo usuario no sufren ninguna regresión funcional. Esto atiende
        // el problema de cumplimiento de que un proceso de terceros reescribía la pertenencia a grupos al arrancar
        // sin consentimiento explícito.
        public static bool AutoJoinGroup { get; set; } = true;

        public static async Task<bool> IsUserInGroup()
        {
            if (Api.Global.Openness().IsUserInGroup())
            {
                // El usuario pertenece al grupo
                return true;
            }
            else
            {
                if (!AutoJoinGroup)
                {
                    // Exclusión explícita: solo comprobar, no añadir automáticamente
                    return false;
                }
                return await Api.Global.Openness().AddUserToGroupAsync();
            }
        }
    }
}
