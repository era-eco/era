using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Era.M1.Bytecode;
using Era.M1.Gc;

namespace Era.M1.Vm
{
    public sealed class EraHttpServerOptions
    {
        public string Host = "127.0.0.1";
        public int Port = 8080;
        public string HandlerName = "handleHttp";
        public string InitName = "init";
        public int MaxHeaderBytes = 16384;
        public int MaxHeaderLines = 100;
        public int MaxBodyBytes = 1048576;
        public int TimeoutMs = 10000;
        public bool LogRequests = true;
    }

    public sealed class EraHttpServer : IDisposable
    {
        private readonly VirtualMachine _vm;
        private readonly EraHttpServerOptions _options;
        private readonly TextWriter _log;
        private readonly TextWriter _errLog;
        private readonly object _vmLock = new object();
        private int _pendingClients;
        private const int MaxPendingClients = 32;

        private readonly int _handlerIndex;
        private readonly bool _hasState;
        private readonly EraValue _stateArg;

        private TcpListener _listener;
        private volatile bool _stopping;
        private int _boundPort;
        private bool _disposed;

        public EraHttpServer(VirtualMachine vm, EraHttpServerOptions options, TextWriter log, TextWriter errLog)
        {
            if (vm == null) throw new ArgumentNullException("vm");
            _vm = vm;
            _options = options ?? new EraHttpServerOptions();
            _log = log ?? Console.Out;
            _errLog = errLog ?? Console.Error;

            _vm.ValidateModule();

            string handlerName = string.IsNullOrEmpty(_options.HandlerName) ? "handleHttp" : _options.HandlerName;
            _handlerIndex = _vm.FindFunctionIndex(handlerName);
            if (_handlerIndex < 0)
            {
                throw new InvalidOperationException(
                    "HTTP handler function '" + handlerName + "' not found. " +
                    "Define 'static function handleHttp using String method, String path and String body returns String' " +
                    "(or stateful 'init()' + 'handleHttp(state, method, path, body)').");
            }

            FunctionEntry handlerEntry = _vm.GetFunctionEntry(_handlerIndex);
            if (handlerEntry == null || handlerEntry.ReturnKind != ReturnKind.ObjectRef)
            {
                throw new InvalidOperationException(
                    "HTTP handler function '" + handlerName + "' must return String.");
            }

            if (handlerEntry.Arity == 4)
            {
                string initName = string.IsNullOrEmpty(_options.InitName) ? "init" : _options.InitName;
                int initIndex = _vm.FindFunctionIndex(initName);
                if (initIndex < 0)
                {
                    throw new InvalidOperationException(
                        "HTTP handler '" + handlerName + "' expects 4 arguments (state, method, path, body), " +
                        "but initializer '" + initName + "()' was not found.");
                }
                FunctionEntry initEntry = _vm.GetFunctionEntry(initIndex);
                if (initEntry == null || initEntry.Arity != 0)
                {
                    throw new InvalidOperationException(
                        "Initializer function '" + initName + "' must take 0 arguments.");
                }
                _hasState = true;
                _stateArg = _vm.InvokeInit(initIndex);
            }
            else if (handlerEntry.Arity == 3)
            {
                _hasState = false;
                _stateArg = EraValue.Null();
            }
            else
            {
                throw new InvalidOperationException(
                    "HTTP handler '" + handlerName + "' must take 3 arguments (method, path, body) " +
                    "or 4 arguments (state, method, path, body). Found " + handlerEntry.Arity + ".");
            }
        }

        public int BoundPort
        {
            get { return _boundPort; }
        }

        public void Start()
        {
            IPAddress ip;
            if (string.Equals(_options.Host, "0.0.0.0", StringComparison.Ordinal))
            {
                ip = IPAddress.Any;
            }
            else if (string.Equals(_options.Host, "::", StringComparison.Ordinal))
            {
                ip = IPAddress.IPv6Any;
            }
            else if (string.Equals(_options.Host, "localhost", StringComparison.OrdinalIgnoreCase))
            {
                ip = IPAddress.Loopback;
            }
            else if (!IPAddress.TryParse(_options.Host, out ip))
            {
                throw new InvalidOperationException("Invalid listen host IP: " + _options.Host);
            }

            _stopping = false;
            _listener = new TcpListener(ip, _options.Port);
            _listener.Start();
            _boundPort = ((IPEndPoint)_listener.LocalEndpoint).Port;

            if (_options.LogRequests)
            {
                _log.WriteLine(
                    "[era serve] Listening on http://" + _options.Host + ":" + _boundPort +
                    " (mode: " + (_hasState ? "stateful" : "stateless") + ")");
                _log.Flush();
            }
        }

        public void RunLoop()
        {
            TcpListener listener = _listener;
            if (listener == null && !_stopping)
            {
                Start();
                listener = _listener;
            }
            while (!_stopping && listener != null)
            {
                TcpClient client;
                try
                {
                    client = listener.AcceptTcpClient();
                }
                catch (SocketException)
                {
                    if (_stopping) break;
                    continue;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }

                // Bound queued connections while the shared VM processes one request at a time.
                if (Interlocked.Increment(ref _pendingClients) > MaxPendingClients)
                {
                    Interlocked.Decrement(ref _pendingClients);
                    client.Close();
                    continue;
                }
                if (!ThreadPool.QueueUserWorkItem(delegate(object state)
                {
                    try { HandleClient((TcpClient)state); }
                    finally { Interlocked.Decrement(ref _pendingClients); }
                }, client))
                {
                    Interlocked.Decrement(ref _pendingClients);
                    client.Close();
                }
            }
        }

        public void Stop()
        {
            _stopping = true;
            TcpListener listener = _listener;
            _listener = null;
            if (listener != null)
            {
                try
                {
                    listener.Stop();
                }
                catch (Exception)
                {
                }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
            lock (_vmLock)
            {
                _vm.DisposeResources();
            }
        }

        private void HandleClient(TcpClient client)
        {
            Stopwatch sw = Stopwatch.StartNew();
            string logMethod = "-";
            string logPath = "-";
            int logStatus = 500;
            try
            {
                using (client)
                {
                    client.NoDelay = true;
                    client.ReceiveTimeout = _options.TimeoutMs;
                    client.SendTimeout = _options.TimeoutMs;

                    using (NetworkStream stream = client.GetStream())
                    {
                        string method;
                        string target;
                        string body;
                        int parseErrStatus;
                        string parseErrMsg;
                        if (!TryReadRequest(stream, out method, out target, out body, out parseErrStatus, out parseErrMsg))
                        {
                            logStatus = parseErrStatus;
                            WriteSimpleJsonError(stream, parseErrStatus, parseErrMsg);
                            return;
                        }

                        logMethod = method;
                        int query = target.IndexOf('?');
                        logPath = query < 0 ? target : target.Substring(0, query);

                        string rawResponse;
                        try
                        {
                            lock (_vmLock)
                            {
                                if (_stopping) return;
                                rawResponse = _vm.InvokeHttpHandler(_handlerIndex, _hasState, _stateArg, method, target, body);
                            }
                        }
                        catch (VmRuntimeException ex)
                        {
                            _errLog.WriteLine("[era serve] Handler error: " + ex.FormatForCli());
                            _errLog.Flush();
                            logStatus = 500;
                            WriteSimpleJsonError(stream, 500, "internal_error");
                            return;
                        }
                        catch (Exception ex)
                        {
                            _errLog.WriteLine("[era serve] Unexpected handler error: " + ex.Message);
                            _errLog.Flush();
                            logStatus = 500;
                            WriteSimpleJsonError(stream, 500, "internal_error");
                            return;
                        }

                        logStatus = WriteEraResponse(stream, method, rawResponse);
                    }
                }
            }
            catch (IOException)
            {
            }
            catch (SocketException)
            {
            }
            finally
            {
                sw.Stop();
                if (_options.LogRequests && logMethod != "-")
                {
                    _log.WriteLine(
                        "[era serve] " + logMethod + " " + logPath + " -> " +
                        logStatus.ToString(CultureInfo.InvariantCulture) + " (" +
                        sw.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture) + " ms)");
                    _log.Flush();
                }
            }
        }

        private bool TryReadRequest(
            NetworkStream stream,
            out string method,
            out string target,
            out string body,
            out int errorStatus,
            out string errorMessage)
        {
            method = null;
            target = null;
            body = string.Empty;
            errorStatus = 400;
            errorMessage = "bad_request";

            List<byte> headerBuf = new List<byte>(512);
            byte[] one = new byte[1];
            int matchState = 0;
            int headerEnd = -1;

            try
            {
                while (headerBuf.Count < _options.MaxHeaderBytes)
                {
                    int read = stream.Read(one, 0, 1);
                    if (read <= 0)
                    {
                        errorStatus = 400;
                        errorMessage = "empty_request";
                        return false;
                    }
                    byte b = one[0];
                    headerBuf.Add(b);
                    if (matchState == 0 && b == '\r') matchState = 1;
                    else if (matchState == 1 && b == '\n') matchState = 2;
                    else if (matchState == 2 && b == '\r') matchState = 3;
                    else if (matchState == 3 && b == '\n')
                    {
                        headerEnd = headerBuf.Count - 4;
                        break;
                    }
                    else
                    {
                        matchState = (b == '\r') ? 1 : 0;
                    }
                }
            }
            catch (IOException)
            {
                errorStatus = 408;
                errorMessage = "request_timeout";
                return false;
            }

            if (headerEnd < 0)
            {
                errorStatus = 431;
                errorMessage = "headers_too_large";
                return false;
            }

            string headerText = Encoding.ASCII.GetString(headerBuf.ToArray(), 0, headerEnd);
            string[] lines = headerText.Split(new string[] { "\r\n" }, StringSplitOptions.None);
            if (lines.Length == 0 || string.IsNullOrEmpty(lines[0]))
            {
                errorStatus = 400;
                errorMessage = "missing_request_line";
                return false;
            }
            if (lines.Length - 1 > _options.MaxHeaderLines)
            {
                errorStatus = 431;
                errorMessage = "too_many_headers";
                return false;
            }

            string[] parts = lines[0].Split(' ');
            if (parts.Length != 3 || string.IsNullOrEmpty(parts[0]) || string.IsNullOrEmpty(parts[1]) ||
                (parts[2] != "HTTP/1.0" && parts[2] != "HTTP/1.1"))
            {
                errorStatus = 400;
                errorMessage = "invalid_request_line";
                return false;
            }

            method = parts[0].ToUpperInvariant();
            target = parts[1];

            int contentLength = 0;
            bool hasContentLength = false;
            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i];
                if (string.IsNullOrEmpty(line)) continue;
                int colon = line.IndexOf(':');
                if (colon <= 0)
                {
                    errorStatus = 400;
                    errorMessage = "malformed_header";
                    return false;
                }
                string hName = line.Substring(0, colon).Trim();
                string hVal = line.Substring(colon + 1).Trim();
                if (string.Equals(hName, "Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
                {
                    errorStatus = 501;
                    errorMessage = string.Equals(hVal, "chunked", StringComparison.OrdinalIgnoreCase)
                        ? "chunked_encoding_not_supported" : "transfer_encoding_not_supported";
                    return false;
                }
                if (string.Equals(hName, "Content-Length", StringComparison.OrdinalIgnoreCase))
                {
                    int parsed;
                    if (!int.TryParse(hVal, NumberStyles.None, CultureInfo.InvariantCulture, out parsed) || parsed < 0)
                    {
                        errorStatus = 400;
                        errorMessage = "invalid_content_length";
                        return false;
                    }
                    if (hasContentLength && parsed != contentLength)
                    {
                        errorStatus = 400;
                        errorMessage = "conflicting_content_length";
                        return false;
                    }
                    hasContentLength = true;
                    contentLength = parsed;
                }
            }

            if (contentLength > _options.MaxBodyBytes)
            {
                errorStatus = 413;
                errorMessage = "payload_too_large";
                return false;
            }

            if (contentLength > 0)
            {
                byte[] bodyBytes = new byte[contentLength];
                int offset = 0;
                try
                {
                    while (offset < contentLength)
                    {
                        int n = stream.Read(bodyBytes, offset, contentLength - offset);
                        if (n <= 0)
                        {
                            errorStatus = 400;
                            errorMessage = "incomplete_body";
                            return false;
                        }
                        offset += n;
                    }
                }
                catch (IOException)
                {
                    errorStatus = 408;
                    errorMessage = "request_timeout";
                    return false;
                }
                body = Encoding.UTF8.GetString(bodyBytes);
            }

            return true;
        }

        private static int WriteEraResponse(NetworkStream stream, string method, string raw)
        {
            if (raw == null)
            {
                raw = string.Empty;
            }

            int status = 200;
            string reason = "OK";
            string contentType = "application/json";
            string body = raw;

            if (raw.StartsWith("HTTP/1.1 ", StringComparison.Ordinal) ||
                raw.StartsWith("HTTP/1.0 ", StringComparison.Ordinal))
            {
                int sep = raw.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                if (sep >= 0)
                {
                    string head = raw.Substring(0, sep);
                    body = raw.Substring(sep + 4);
                    string[] hLines = head.Split(new string[] { "\r\n" }, StringSplitOptions.None);
                    if (hLines.Length > 0)
                    {
                        string[] statusParts = hLines[0].Split(new char[] { ' ' }, 3);
                        int parsedStatus;
                        if (statusParts.Length >= 2 &&
                            int.TryParse(statusParts[1], NumberStyles.None, CultureInfo.InvariantCulture, out parsedStatus))
                        {
                            status = parsedStatus;
                            reason = statusParts.Length >= 3 ? statusParts[2] : ReasonFor(status);
                        }
                    }
                    for (int i = 1; i < hLines.Length; i++)
                    {
                        int colon = hLines[i].IndexOf(':');
                        if (colon > 0)
                        {
                            string hn = hLines[i].Substring(0, colon).Trim();
                            string hv = hLines[i].Substring(colon + 1).Trim();
                            if (string.Equals(hn, "Content-Type", StringComparison.OrdinalIgnoreCase))
                            {
                                contentType = hv;
                            }
                        }
                    }
                }
            }

            byte[] bodyBytes = Encoding.UTF8.GetBytes(body);
            StringBuilder resp = new StringBuilder();
            resp.Append("HTTP/1.1 ");
            resp.Append(status.ToString(CultureInfo.InvariantCulture));
            resp.Append(' ');
            resp.Append(reason);
            resp.Append("\r\nContent-Type: ");
            resp.Append(contentType);
            resp.Append("\r\nContent-Length: ");
            resp.Append(bodyBytes.Length.ToString(CultureInfo.InvariantCulture));
            resp.Append("\r\nConnection: close\r\nX-Powered-By: ERA\r\n\r\n");

            byte[] headBytes = Encoding.ASCII.GetBytes(resp.ToString());
            stream.Write(headBytes, 0, headBytes.Length);
            if (!string.Equals(method, "HEAD", StringComparison.Ordinal) && bodyBytes.Length > 0)
            {
                stream.Write(bodyBytes, 0, bodyBytes.Length);
            }
            stream.Flush();
            return status;
        }

        private static void WriteSimpleJsonError(NetworkStream stream, int status, string code)
        {
            string body = "{\"error\":\"" + code + "\"}";
            byte[] bodyBytes = Encoding.UTF8.GetBytes(body);
            string head =
                "HTTP/1.1 " + status.ToString(CultureInfo.InvariantCulture) + " " + ReasonFor(status) +
                "\r\nContent-Type: application/json\r\nContent-Length: " +
                bodyBytes.Length.ToString(CultureInfo.InvariantCulture) +
                "\r\nConnection: close\r\nX-Powered-By: ERA\r\n\r\n";
            byte[] headBytes = Encoding.ASCII.GetBytes(head);
            stream.Write(headBytes, 0, headBytes.Length);
            stream.Write(bodyBytes, 0, bodyBytes.Length);
            stream.Flush();
        }

        private static string ReasonFor(int status)
        {
            switch (status)
            {
                case 200: return "OK";
                case 201: return "Created";
                case 204: return "No Content";
                case 400: return "Bad Request";
                case 401: return "Unauthorized";
                case 403: return "Forbidden";
                case 404: return "Not Found";
                case 405: return "Method Not Allowed";
                case 408: return "Request Timeout";
                case 409: return "Conflict";
                case 413: return "Payload Too Large";
                case 431: return "Request Header Fields Too Large";
                case 500: return "Internal Server Error";
                case 501: return "Not Implemented";
                default: return "Status";
            }
        }
    }
}
