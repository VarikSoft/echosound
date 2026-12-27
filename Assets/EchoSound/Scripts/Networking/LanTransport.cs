using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace EchoSound.Networking
{
    internal interface ICrewTransport : IDisposable
    {
        void Start();
        void Send(string json, bool transient = false);
    }

    // Length-prefixed UTF-8 frames. Socket work stays off the Unity thread.
    internal sealed class LanTransport : ICrewTransport
    {
        internal const int MaxFrame = 32768;
        private const int TransientLimit = 64;
        private readonly TcpClient socket;
        private readonly NetworkStream stream;
        private readonly BlockingCollection<byte[]> outgoing = new(96);
        private readonly Action<LanTransport, string> received;
        private readonly Action<LanTransport> disconnected;
        private int closed;

        public LanTransport(TcpClient socket, Action<LanTransport, string> received,
            Action<LanTransport> disconnected)
        {
            this.socket = socket;
            this.received = received;
            this.disconnected = disconnected;
            socket.NoDelay = true;
            stream = socket.GetStream();
        }

        public void Start()
        {
            new Thread(ReadLoop) { IsBackground = true, Name = "EchoSound LAN reader" }.Start();
            new Thread(WriteLoop) { IsBackground = true, Name = "EchoSound LAN writer" }.Start();
        }

        public void Send(string json, bool transient = false)
        {
            if (Volatile.Read(ref closed) != 0) return;
            byte[] data = Encoding.UTF8.GetBytes(json);
            if (data.Length == 0 || data.Length > MaxFrame) return;
            // Transient frames (voice) are dropped early, leaving room for reliable messages.
            if (transient && outgoing.Count >= TransientLimit) return;
            try
            {
                if (!outgoing.TryAdd(data) && !transient) Dispose();
            }
            catch (InvalidOperationException) { Dispose(); }
        }

        private void ReadLoop()
        {
            try
            {
                using var reader = new BinaryReader(stream, Encoding.UTF8, true);
                while (Volatile.Read(ref closed) == 0)
                {
                    int count = reader.ReadInt32();
                    if (count < 1 || count > MaxFrame) break;
                    byte[] data = reader.ReadBytes(count);
                    if (data.Length != count) break;
                    received(this, Encoding.UTF8.GetString(data));
                }
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            catch (SocketException) { }
            finally { Dispose(); }
        }

        private void WriteLoop()
        {
            try
            {
                using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
                foreach (byte[] data in outgoing.GetConsumingEnumerable())
                {
                    writer.Write(data.Length);
                    writer.Write(data);
                    writer.Flush();
                }
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            catch (SocketException) { }
            finally { Dispose(); }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref closed, 1) != 0) return;
            outgoing.CompleteAdding();
            socket.Close();
            disconnected(this);
        }
    }
}
