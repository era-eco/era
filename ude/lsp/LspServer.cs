using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Era.Ude.Core;

namespace Era.Ude.Lsp
{
    // Stdio JSON-RPC 2.0 Language Server for ERA backed by EraWorkspaceService.
    public sealed class LspServer
    {
        private static readonly string[] EraKeywords = new string[]
        {
            "function", "using", "and", "returns", "return", "print", "end",
            "if", "else", "loop", "for", "while", "break", "continue",
            "type", "set", "new", "null", "true", "false",
            "use", "static", "const", "of"
        };

        private static readonly string[] EraTypes = new string[]
        {
            "int", "long", "float", "double", "bool", "void",
            "String", "Integer", "Long", "Float", "Double", "Boolean",
            "List", "Map", "Set", "Collections",
            "Regex", "Logger", "LogLevel", "Json", "JsonValue", "Csv",
            "Hash", "Base64", "Uuid", "SecureRandom",
            "SimpleEraFileObject", "EraCompilerTool", "EraFileKind"
        };

        private readonly Stream _input;
        private readonly Stream _output;
        private readonly Dictionary<string, string> _documents = new Dictionary<string, string>(StringComparer.Ordinal);
        private bool _shutdownRequested;

        public LspServer(Stream input, Stream output)
        {
            if (input == null) throw new ArgumentNullException("input");
            if (output == null) throw new ArgumentNullException("output");
            _input = input;
            _output = output;
        }

        public int Run()
        {
            while (true)
            {
                string raw = ReadMessage(_input);
                if (raw == null)
                {
                    return _shutdownRequested ? 0 : 1;
                }

                Dictionary<string, object> msg;
                try
                {
                    msg = JsonCodec.Parse(raw) as Dictionary<string, object>;
                }
                catch (FormatException ex)
                {
                    SendError(null, -32700, "Parse error: " + ex.Message);
                    continue;
                }

                if (msg == null)
                {
                    continue;
                }

                object idObj;
                bool hasId = msg.TryGetValue("id", out idObj);
                string method = GetString(msg, "method");
                var paramMap = GetMap(msg, "params");

                if (string.Equals(method, "exit", StringComparison.Ordinal))
                {
                    return _shutdownRequested ? 0 : 1;
                }

                if (string.Equals(method, "shutdown", StringComparison.Ordinal))
                {
                    _shutdownRequested = true;
                    if (hasId)
                    {
                        SendResponse(idObj, null);
                    }
                    continue;
                }

                HandleMessage(method, paramMap, idObj, hasId);
            }
        }

        private void HandleMessage(string method, Dictionary<string, object> p, object idObj, bool hasId)
        {
            if (string.Equals(method, "initialize", StringComparison.Ordinal))
            {
                var caps = new Dictionary<string, object>();
                caps["textDocumentSync"] = 1; // Full sync
                caps["documentSymbolProvider"] = true;
                caps["definitionProvider"] = true;
                caps["completionProvider"] = new Dictionary<string, object>();

                var serverInfo = new Dictionary<string, object>();
                serverInfo["name"] = "era-lsp";
                serverInfo["version"] = "0.3.0";

                var res = new Dictionary<string, object>();
                res["capabilities"] = caps;
                res["serverInfo"] = serverInfo;

                if (hasId) SendResponse(idObj, res);
                return;
            }

            if (string.Equals(method, "initialized", StringComparison.Ordinal))
            {
                return;
            }

            if (string.Equals(method, "textDocument/didOpen", StringComparison.Ordinal))
            {
                var td = GetMap(p, "textDocument");
                string uri = GetString(td, "uri");
                string text = GetString(td, "text");
                if (!string.IsNullOrEmpty(uri))
                {
                    _documents[uri] = text ?? string.Empty;
                    PublishDiagnostics(uri, _documents[uri]);
                }
                return;
            }

            if (string.Equals(method, "textDocument/didChange", StringComparison.Ordinal))
            {
                var td = GetMap(p, "textDocument");
                string uri = GetString(td, "uri");
                var changes = GetList(p, "contentChanges");
                if (!string.IsNullOrEmpty(uri) && changes != null && changes.Count > 0)
                {
                    var last = changes[changes.Count - 1] as Dictionary<string, object>;
                    string text = GetString(last, "text");
                    _documents[uri] = text ?? string.Empty;
                    PublishDiagnostics(uri, _documents[uri]);
                }
                return;
            }

            if (string.Equals(method, "textDocument/didClose", StringComparison.Ordinal))
            {
                var td = GetMap(p, "textDocument");
                string uri = GetString(td, "uri");
                if (!string.IsNullOrEmpty(uri))
                {
                    _documents.Remove(uri);
                    SendDiagnosticsNotification(uri, new List<object>());
                }
                return;
            }

            if (string.Equals(method, "textDocument/documentSymbol", StringComparison.Ordinal))
            {
                var td = GetMap(p, "textDocument");
                string uri = GetString(td, "uri");
                string text = string.Empty;
                if (!string.IsNullOrEmpty(uri))
                {
                    _documents.TryGetValue(uri, out text);
                    if (text == null)
                    {
                        string path = UriToPath(uri);
                        if (File.Exists(path))
                        {
                            text = File.ReadAllText(path, Encoding.UTF8);
                        }
                    }
                }

                AnalyzeResult analyzed = EraWorkspaceService.Analyze(UriToPath(uri), text ?? string.Empty);
                var symbols = new List<object>();
                for (int i = 0; i < analyzed.Symbols.Count; i++)
                {
                    FunctionSymbolInfo sym = analyzed.Symbols[i];
                    int line0 = Math.Max(0, sym.Line - 1);
                    int col0 = Math.Max(0, sym.Column - 1);

                    var posStart = new Dictionary<string, object>();
                    posStart["line"] = line0;
                    posStart["character"] = col0;

                    var posEnd = new Dictionary<string, object>();
                    posEnd["line"] = line0;
                    posEnd["character"] = col0 + Math.Max(1, sym.Name.Length);

                    var range = new Dictionary<string, object>();
                    range["start"] = posStart;
                    range["end"] = posEnd;

                    var loc = new Dictionary<string, object>();
                    loc["uri"] = uri ?? string.Empty;
                    loc["range"] = range;

                    var entry = new Dictionary<string, object>();
                    entry["name"] = sym.Signature;
                    entry["kind"] = 12; // Function
                    entry["location"] = loc;
                    symbols.Add(entry);
                }

                if (hasId) SendResponse(idObj, symbols);
                return;
            }

            if (string.Equals(method, "textDocument/completion", StringComparison.Ordinal))
            {
                var items = new List<object>(EraKeywords.Length + EraTypes.Length);
                for (int i = 0; i < EraKeywords.Length; i++)
                {
                    var item = new Dictionary<string, object>();
                    item["label"] = EraKeywords[i];
                    item["kind"] = 14; // Keyword
                    items.Add(item);
                }
                for (int i = 0; i < EraTypes.Length; i++)
                {
                    var item = new Dictionary<string, object>();
                    item["label"] = EraTypes[i];
                    item["kind"] = 7; // Class / Type
                    items.Add(item);
                }
                if (hasId) SendResponse(idObj, items);
                return;
            }

            if (string.Equals(method, "textDocument/definition", StringComparison.Ordinal))
            {
                var td = GetMap(p, "textDocument");
                var pos = GetMap(p, "position");
                string uri = GetString(td, "uri");
                string docPath = UriToPath(uri);
                string text = null;
                if (!string.IsNullOrEmpty(uri))
                {
                    _documents.TryGetValue(uri, out text);
                }
                if (text == null && !string.IsNullOrEmpty(docPath) && File.Exists(docPath))
                {
                    text = File.ReadAllText(docPath, Encoding.UTF8);
                }

                int line0 = GetInt(pos, "line", 0);
                int char0 = GetInt(pos, "character", 0);
                string targetPath;
                int targetLine1;
                int targetCol1;
                if (EraWorkspaceService.ResolveDefinition(docPath, text ?? string.Empty, line0, char0, out targetPath, out targetLine1, out targetCol1))
                {
                    var start = new Dictionary<string, object>();
                    start["line"] = Math.Max(0, targetLine1 - 1);
                    start["character"] = Math.Max(0, targetCol1 - 1);
                    var end = new Dictionary<string, object>();
                    end["line"] = Math.Max(0, targetLine1 - 1);
                    end["character"] = Math.Max(0, targetCol1);

                    var range = new Dictionary<string, object>();
                    range["start"] = start;
                    range["end"] = end;

                    var loc = new Dictionary<string, object>();
                    loc["uri"] = string.IsNullOrEmpty(targetPath) ? (uri ?? string.Empty) : new Uri(Path.GetFullPath(targetPath)).AbsoluteUri;
                    loc["range"] = range;

                    if (hasId) SendResponse(idObj, loc);
                }
                else
                {
                    if (hasId) SendResponse(idObj, null);
                }
                return;
            }

            if (hasId)
            {
                SendError(idObj, -32601, "Method not found: " + (method ?? string.Empty));
            }
        }

        private void PublishDiagnostics(string uri, string text)
        {
            AnalyzeResult analyzed = EraWorkspaceService.Analyze(UriToPath(uri), text);
            var diags = new List<object>();

            for (int i = 0; i < analyzed.Diagnostics.Count; i++)
            {
                UdeDiagnostic d = analyzed.Diagnostics[i];
                int line0 = Math.Max(0, d.Line - 1);
                int col0 = Math.Max(0, d.Column - 1);

                var start = new Dictionary<string, object>();
                start["line"] = line0;
                start["character"] = col0;

                var end = new Dictionary<string, object>();
                end["line"] = line0;
                end["character"] = col0 + Math.Max(1, d.Length);

                var range = new Dictionary<string, object>();
                range["start"] = start;
                range["end"] = end;

                var item = new Dictionary<string, object>();
                item["range"] = range;
                item["severity"] = d.IsWarning ? 2 : 1; // 1 = Error, 2 = Warning
                if (!string.IsNullOrEmpty(d.Code))
                {
                    item["code"] = d.Code;
                }
                item["source"] = d.IsWarning ? "guardian" : ("erac (" + d.Phase + ")");
                item["message"] = d.Message;
                diags.Add(item);
            }

            SendDiagnosticsNotification(uri, diags);
        }

        private void SendDiagnosticsNotification(string uri, List<object> diagnostics)
        {
            var payload = new Dictionary<string, object>();
            payload["uri"] = uri;
            payload["diagnostics"] = diagnostics;

            var notif = new Dictionary<string, object>();
            notif["jsonrpc"] = "2.0";
            notif["method"] = "textDocument/publishDiagnostics";
            notif["params"] = payload;
            WriteMessage(_output, JsonCodec.Stringify(notif));
        }

        private void SendResponse(object id, object result)
        {
            var resp = new Dictionary<string, object>();
            resp["jsonrpc"] = "2.0";
            resp["id"] = id;
            resp["result"] = result;
            WriteMessage(_output, JsonCodec.Stringify(resp));
        }

        private void SendError(object id, int code, string message)
        {
            var err = new Dictionary<string, object>();
            err["code"] = code;
            err["message"] = message;

            var resp = new Dictionary<string, object>();
            resp["jsonrpc"] = "2.0";
            resp["id"] = id;
            resp["error"] = err;
            WriteMessage(_output, JsonCodec.Stringify(resp));
        }

        public static string ReadMessage(Stream stream)
        {
            int contentLength = -1;
            while (true)
            {
                string line = ReadHeaderLine(stream);
                if (line == null)
                {
                    return null;
                }
                if (line.Length == 0)
                {
                    break;
                }
                const string prefix = "Content-Length:";
                if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    string num = line.Substring(prefix.Length).Trim();
                    int parsed;
                    if (int.TryParse(num, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) && parsed >= 0)
                    {
                        contentLength = parsed;
                    }
                }
            }

            if (contentLength < 0)
            {
                return null;
            }

            byte[] buf = new byte[contentLength];
            int totalRead = 0;
            while (totalRead < contentLength)
            {
                int read = stream.Read(buf, totalRead, contentLength - totalRead);
                if (read <= 0)
                {
                    return null;
                }
                totalRead += read;
            }
            return Encoding.UTF8.GetString(buf, 0, totalRead);
        }

        public static void WriteMessage(Stream stream, string json)
        {
            byte[] body = Encoding.UTF8.GetBytes(json ?? string.Empty);
            string header = "Content-Length: " + body.Length.ToString(CultureInfo.InvariantCulture) + "\r\n\r\n";
            byte[] headerBytes = Encoding.ASCII.GetBytes(header);
            stream.Write(headerBytes, 0, headerBytes.Length);
            stream.Write(body, 0, body.Length);
            stream.Flush();
        }

        private static string ReadHeaderLine(Stream stream)
        {
            var bytes = new List<byte>(64);
            while (true)
            {
                int b = stream.ReadByte();
                if (b < 0)
                {
                    return bytes.Count == 0 ? null : Encoding.ASCII.GetString(bytes.ToArray());
                }
                if (b == '\n')
                {
                    if (bytes.Count > 0 && bytes[bytes.Count - 1] == (byte)'\r')
                    {
                        bytes.RemoveAt(bytes.Count - 1);
                    }
                    return Encoding.ASCII.GetString(bytes.ToArray());
                }
                bytes.Add((byte)b);
            }
        }

        public static string UriToPath(string uriText)
        {
            if (string.IsNullOrEmpty(uriText))
            {
                return "<untitled.era>";
            }
            Uri parsed;
            if (Uri.TryCreate(uriText, UriKind.Absolute, out parsed) && parsed.IsFile)
            {
                return parsed.LocalPath;
            }
            return uriText;
        }

        private static string GetString(Dictionary<string, object> map, string key)
        {
            if (map == null) return null;
            object val;
            if (map.TryGetValue(key, out val))
            {
                return val as string;
            }
            return null;
        }

        private static int GetInt(Dictionary<string, object> map, string key, int fallback)
        {
            if (map == null) return fallback;
            object val;
            if (map.TryGetValue(key, out val) && val != null)
            {
                try
                {
                    return Convert.ToInt32(val, CultureInfo.InvariantCulture);
                }
                catch
                {
                }
            }
            return fallback;
        }

        private static Dictionary<string, object> GetMap(Dictionary<string, object> map, string key)
        {
            if (map == null) return null;
            object val;
            if (map.TryGetValue(key, out val))
            {
                return val as Dictionary<string, object>;
            }
            return null;
        }

        private static List<object> GetList(Dictionary<string, object> map, string key)
        {
            if (map == null) return null;
            object val;
            if (map.TryGetValue(key, out val))
            {
                return val as List<object>;
            }
            return null;
        }
    }

    public static class LspMain
    {
        public static int RunArgs(string[] args)
        {
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--version", StringComparison.Ordinal) ||
                        string.Equals(args[i], "-v", StringComparison.Ordinal))
                    {
                        Console.WriteLine("era-lsp 0.3.0");
                        return 0;
                    }
                    if (string.Equals(args[i], "--help", StringComparison.Ordinal) ||
                        string.Equals(args[i], "-h", StringComparison.Ordinal))
                    {
                        Console.WriteLine("Usage: era-lsp [--stdio] [--version] [--help]");
                        return 0;
                    }
                }
            }
            return RunStdio();
        }

        public static int RunStdio()
        {
            using (Stream input = Console.OpenStandardInput())
            using (Stream output = Console.OpenStandardOutput())
            {
                var server = new LspServer(input, output);
                return server.Run();
            }
        }

#if ERA_LSP_EXE
        public static int Main(string[] args)
        {
            return RunArgs(args);
        }
#endif
    }
}
