using System;
using System.Collections.Concurrent;
using System.IO;

namespace TiaMcpServer
{
    /// <summary>
    /// Flujo bloqueante seguro entre hilos, respaldado por una cola concurrente.
    /// Un hilo escribe (lado HTTP) y otro lee (lado del SDK MCP).
    /// Read se bloquea hasta que haya datos disponibles; Write nunca se bloquea.
    /// </summary>
    internal sealed class McpBlockingStream : Stream
    {
        private readonly BlockingCollection<byte[]> _chunks = new BlockingCollection<byte[]>();
        private byte[] _current = Array.Empty<byte>();
        private int _currentOffset = 0;
        private bool _completed = false;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (count <= 0) return 0;

            // Devuelve bytes del fragmento actual si aún quedan
            if (_currentOffset < _current.Length)
            {
                int available = _current.Length - _currentOffset;
                int toRead = Math.Min(count, available);
                Array.Copy(_current, _currentOffset, buffer, offset, toRead);
                _currentOffset += toRead;
                return toRead;
            }

            // Espera al siguiente fragmento; devuelve 0 cuando el flujo termina
            if (_completed) return 0;

            try
            {
                _current = _chunks.Take();
            }
            catch (InvalidOperationException)
            {
                // La colección se completó
                _completed = true;
                return 0;
            }

            _currentOffset = 0;
            int toRead2 = Math.Min(count, _current.Length);
            Array.Copy(_current, 0, buffer, offset, toRead2);
            _currentOffset = toRead2;
            return toRead2;
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (count <= 0) return;
            var chunk = new byte[count];
            Array.Copy(buffer, offset, chunk, 0, count);
            _chunks.Add(chunk);
        }

        /// <summary>Indica que no se escribirán más datos.</summary>
        public void CompleteWriting() => _chunks.CompleteAdding();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
