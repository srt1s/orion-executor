// D:\toprak executor\Rp2040Bridge.cs
using System;
using System.IO.Ports;
using System.Threading;
using System.Threading.Tasks;

namespace toprak_executor
{
    public sealed class Rp2040Bridge : IDisposable
    {
        private readonly object _sync = new object();
        private SerialPort _port;
        private string _portName;
        private string _lastState;

        public bool IsConnected
        {
            get
            {
                lock (_sync)
                {
                    return _port != null && _port.IsOpen;
                }
            }
        }

        public string PortName
        {
            get
            {
                lock (_sync)
                {
                    return _portName;
                }
            }
        }

        public Task<string> AutoConnectAsync()
        {
            return Task.Run(() =>
            {
                lock (_sync)
                {
                    if (_port != null && _port.IsOpen)
                        return _portName;
                }

                foreach (string name in SerialPort.GetPortNames())
                {
                    if (TryHandshake(name, out SerialPort opened))
                    {
                        lock (_sync)
                        {
                            _port = opened;
                            _portName = name;
                            _lastState = null;
                        }
                        return name;
                    }
                }
                return null;
            });
        }

        private static bool TryHandshake(string portName, out SerialPort opened)
        {
            opened = null;
            SerialPort sp = null;
            try
            {
                sp = new SerialPort(portName, 115200, Parity.None, 8, StopBits.One)
                {
                    ReadTimeout = 400,
                    WriteTimeout = 400,
                    DtrEnable = true,
                    NewLine = "\n"
                };
                sp.Open();
                Thread.Sleep(80);
                sp.DiscardInBuffer();
                sp.WriteLine("PING");
                Thread.Sleep(120);
                string resp = sp.ReadExisting();
                if (!string.IsNullOrEmpty(resp) && resp.Contains("PONG:RP2040-TE"))
                {
                    opened = sp;
                    return true;
                }
            }
            catch
            {
            }

            try { sp?.Dispose(); } catch { }
            return false;
        }

        public bool SendCommand(string cmd)
        {
            lock (_sync)
            {
                if (_port == null || !_port.IsOpen)
                    return false;
                try
                {
                    _port.WriteLine(cmd);
                    return true;
                }
                catch
                {
                    CloseUnsafe();
                    return false;
                }
            }
        }

        public void SetState(string state)
        {
            if (string.IsNullOrEmpty(state)) return;
            lock (_sync)
            {
                if (state == _lastState) return;
                _lastState = state;
            }
            SendCommand("STATE:" + state);
        }

        public void FlashExec(string restoreState)
        {
            Task.Run(async () =>
            {
                if (!SendCommand("STATE:EXEC"))
                    return;
                await Task.Delay(350).ConfigureAwait(false);
                lock (_sync) { _lastState = null; }
                SetState(restoreState);
            });
        }

        private void CloseUnsafe()
        {
            try { _port?.Close(); } catch { }
            try { _port?.Dispose(); } catch { }
            _port = null;
            _portName = null;
            _lastState = null;
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_port != null && _port.IsOpen)
                {
                    try { _port.WriteLine("ANTIAFK:0"); } catch { }
                    try { _port.WriteLine("STATE:IDLE"); } catch { }
                }
                CloseUnsafe();
            }
        }
    }
}
