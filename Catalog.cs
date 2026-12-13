using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace T3Models
{
    // Keep only the fields used by the catalog. Provider credentials and account
    // metadata must never be serialized to the cache or shown in an error.
    internal sealed class Snapshot
    {
        public List<Provider> Providers { get; set; }
        public bool Live { get; set; }
        public DateTime UpdatedUtc { get; set; }
        public string Warning { get; set; }
    }

    internal sealed class Provider
    {
        public string Id { get; set; }
        public string Driver { get; set; }
        public string Name { get; set; }
        public string Status { get; set; }
        public string Version { get; set; }
        public bool Enabled { get; set; }
        public List<Model> Models { get; set; }
    }

    internal sealed class Model
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public List<string> Reasoning { get; set; }
    }

    internal static class Catalog
    {
        private const int MaxBytes = 16 * 1024 * 1024;
        private static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        private static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".t3");
        private static readonly string Cache = Path.Combine(Local, "T3 Code Models", "catalog.json");
        private static readonly Encoding Utf8 = new UTF8Encoding(false);

        private static JavaScriptSerializer Json()
        {
            return new JavaScriptSerializer { MaxJsonLength = MaxBytes };
        }

        public static Snapshot Cached()
        {
            try
            {
                if (!File.Exists(Cache) || new FileInfo(Cache).Length > MaxBytes) return null;
                var s = Json().Deserialize<Snapshot>(File.ReadAllText(Cache, Utf8));
                if (s == null || s.UpdatedUtc == default(DateTime) || s.Providers == null ||
                    s.Providers.Any(p => p == null || String.IsNullOrEmpty(p.Id) || p.Name == null ||
                        p.Status == null || p.Driver == null || p.Models == null ||
                        p.Models.Any(m => m == null || String.IsNullOrEmpty(m.Id) || m.Name == null ||
                            m.Reasoning == null || m.Reasoning.Contains(null)))) return null;
                s.Live = false;
                s.Warning = "";
                return s;
            }
            catch (Exception) { return null; }
        }

        private static void Save(Snapshot value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Cache));
            string temp = Cache + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, Json().Serialize(value), Utf8);
                if (File.Exists(Cache)) File.Replace(temp, Cache, null);
                else File.Move(temp, Cache);
            }
            finally { File.Delete(temp); }
        }

        private static string Executable()
        {
            foreach (string root in new[] { Path.Combine(Local, "Programs"), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
            {
                foreach (string name in new[] { "T3 Code.exe", "T3 Code (Nightly).exe" })
                {
                    string path = Path.Combine(root, "t3code", name);
                    if (File.Exists(path)) return path;
                }
            }
            throw new FileNotFoundException("Установите настольное приложение T3 Code.");
        }

        public static void OpenT3()
        {
            string path = Executable();
            var start = new ProcessStartInfo(path) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(path) };
            start.EnvironmentVariables.Remove("ELECTRON_RUN_AS_NODE");
            start.EnvironmentVariables.Remove("T3CODE_DESKTOP_CLI_LAUNCHER");
            using (Process.Start(start)) { }
        }

        private static Uri Endpoint()
        {
            var runtime = Json().DeserializeObject(File.ReadAllText(Path.Combine(Home, "userdata", "server-runtime.json"), Utf8));
            Uri origin;
            if (!Uri.TryCreate(Text(runtime, "origin"), UriKind.Absolute, out origin) ||
                origin.Scheme != "http" || (origin.Host != "127.0.0.1" && origin.Host != "localhost") ||
                origin.UserInfo.Length != 0 || origin.PathAndQuery != "/" || origin.Fragment.Length != 0 ||
                origin.Port < 1) throw new InvalidDataException();
            return new Uri("ws://127.0.0.1:" + origin.Port + "/ws?orchestrationProtocol=2");
        }

        private static string Cli(string exe, string action, string args)
        {
            string cli = Path.Combine(Path.GetDirectoryName(exe), @"resources\server.asar\apps\server\dist\bin.mjs");
            var start = new ProcessStartInfo(exe, "\"" + cli + "\" auth session " + action + " --base-dir \"" + Home + "\" " + args) {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                RedirectStandardError = true, StandardOutputEncoding = Utf8, WorkingDirectory = Path.GetDirectoryName(exe)
            };
            start.EnvironmentVariables["ELECTRON_RUN_AS_NODE"] = "1";
            start.EnvironmentVariables["T3CODE_DESKTOP_CLI_LAUNCHER"] = "1";
            start.EnvironmentVariables["T3CODE_HOME"] = Home;
            using (var proc = Process.Start(start))
            {
                var output = proc.StandardOutput.ReadToEndAsync();
                var errors = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(30000))
                {
                    proc.Kill();
                    throw new TimeoutException();
                }
                if (proc.ExitCode != 0 || !Task.WaitAll(new Task[] { output, errors }, 3000))
                    throw new InvalidOperationException();
                return output.Result.TrimStart('\uFEFF');
            }
        }

        // Called on a worker thread. A single short-lived session covers one
        // load, including explicit refreshes. It is revoked even on RPC errors.
        public static Snapshot Load(bool refresh)
        {
            Snapshot result = null;
            string exe = null, sessionId = null;
            try
            {
                exe = Executable();
                Uri endpoint = Endpoint();
                var auth = Json().DeserializeObject(Cli(exe, "issue",
                    "--ttl 2m --label \"T3 Code Models\" --scope orchestration:read --scope providers:manage --json"));
                sessionId = Text(auth, "sessionId", "id") ?? Text(Field(auth, "session"), "sessionId", "id");
                string token = Text(auth, "token", "accessToken");
                if (String.IsNullOrEmpty(sessionId) || String.IsNullOrEmpty(token)) throw new InvalidDataException();
                result = Fetch(endpoint, token, refresh).GetAwaiter().GetResult();
                try { Save(result); }
                catch (Exception) { result.Warning += " Не удалось сохранить каталог на диск."; }
            }
            catch (Exception)
            {
                result = Cached() ?? new Snapshot { Providers = new List<Provider>() };
                result.Warning = (result.UpdatedUtc != default(DateTime) ? "Показана сохранённая копия. " : "") +
                    (exe == null ? "Установите T3 Code и запустите его." : "Нет связи с T3 Code. Откройте приложение и обновите каталог.");
            }
            finally
            {
                if (!String.IsNullOrEmpty(sessionId) && sessionId.All(c => Char.IsLetterOrDigit(c) || "-_:.".Contains(c)))
                {
                    try { Cli(exe, "revoke", sessionId); }
                    catch (Exception)
                    {
                        if (result != null) result.Warning += " Временный сеанс T3 истечёт через две минуты.";
                    }
                }
            }
            result.Warning = result.Warning.Trim();
            return result;
        }

        private static async Task<Snapshot> Fetch(Uri endpoint, string token, bool refresh)
        {
            var rows = await Request(endpoint, token, null).ConfigureAwait(false);
            var result = new Snapshot { Live = true, Warning = "", Providers = rows.Select(Parse).ToList() };
            var failed = new List<string>();
            if (refresh)
            {
                for (int i = 0; i < rows.Length; i++)
                {
                    var p = result.Providers[i];
                    if (!p.Enabled || !Yes(rows[i], "installed") || Text(Field(rows[i], "auth"), "status") != "authenticated") continue;
                    try
                    {
                        var updated = await Request(endpoint, token, p.Id).ConfigureAwait(false);
                        // Only replace the target. A failed provider must not
                        // erase another provider's successfully refreshed list.
                        result.Providers[i] = Parse(updated.First(x => Text(x, "instanceId") == p.Id));
                    }
                    catch (Exception) { failed.Add(p.Name); }
                }
            }
            if (failed.Count > 0) result.Warning = "Не удалось обновить " + String.Join(", ", failed) + ".";
            result.UpdatedUtc = DateTime.UtcNow;
            return result;
        }

        private static async Task<Map[]> Request(Uri endpoint, string token, string instanceId)
        {
            var json = Json();
            var payload = new Map { { "refreshModels", instanceId != null } };
            if (instanceId != null)
            {
                payload["fresh"] = true;
                payload["instanceId"] = instanceId;
            }
            var request = new { _tag = "Request", id = "1", tag = "server.refreshProviders", payload, headers = new string[0] };
            using (var socket = new ClientWebSocket())
            using (var timeout = new CancellationTokenSource(50000))
            {
                // Never route the Authorization header through a system proxy.
                socket.Options.Proxy = new WebProxy();
                socket.Options.SetRequestHeader("Authorization", "Bearer " + token);
                var ct = timeout.Token;
                await socket.ConnectAsync(endpoint, ct).ConfigureAwait(false);
                await Send(socket, json.Serialize(request), ct).ConfigureAwait(false);
                var bytes = new ArraySegment<byte>(new byte[32768]);
                using (var buffer = new MemoryStream())
                {
                    while (true)
                    {
                        var fragment = await socket.ReceiveAsync(bytes, ct).ConfigureAwait(false);
                        if (fragment.MessageType != WebSocketMessageType.Text || buffer.Length + fragment.Count > MaxBytes)
                            throw new InvalidDataException();
                        buffer.Write(bytes.Array, 0, fragment.Count);
                        if (!fragment.EndOfMessage) continue;
                        var decoded = json.DeserializeObject(Utf8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length));
                        buffer.SetLength(0);
                        foreach (var msg in decoded as object[] ?? new[] { decoded })
                        {
                            if (Text(msg, "_tag") == "Ping")
                                await Send(socket, "{\"_tag\":\"Pong\"}", ct).ConfigureAwait(false);
                            if (Text(msg, "_tag") != "Exit" || Convert.ToString(Field(msg, "requestId")) != "1") continue;
                            var exit = Field(msg, "exit");
                            if (Text(exit, "_tag") != "Success") throw new InvalidOperationException();
                            var providers = Field(Field(exit, "value"), "providers") as object[];
                            if (providers == null) throw new InvalidDataException();
                            return providers.Cast<Map>().ToArray();
                        }
                    }
                }
            }
        }

        private static Task Send(ClientWebSocket socket, string text, CancellationToken ct)
        {
            return socket.SendAsync(new ArraySegment<byte>(Utf8.GetBytes(text)), WebSocketMessageType.Text, true, ct);
        }

        private static object Field(object obj, string key)
        {
            var map = obj as Map;
            object value;
            return map != null && map.TryGetValue(key, out value) ? value : null;
        }

        private static string Text(object obj, params string[] keys)
        {
            return keys.Select(k => Field(obj, k) as string).FirstOrDefault(s => !String.IsNullOrWhiteSpace(s));
        }

        private static bool Yes(object obj, string key) { return Object.Equals(Field(obj, key), true); }
        private static IEnumerable<Map> Items(object obj, string key)
        {
            return (Field(obj, key) as object[] ?? new object[0]).OfType<Map>();
        }

        private static Provider Parse(Map row)
        {
            string id = Text(row, "instanceId");
            if (id == null) throw new InvalidDataException();
            bool enabled = Yes(row, "enabled");
            var provider = new Provider {
                Id = id, Name = Text(row, "displayName", "name") ?? id, Driver = Text(row, "driver") ?? id,
                Version = Text(row, "version") ?? "", Enabled = enabled, Models = new List<Model>(),
                Status = !enabled ? "disabled" : Text(Field(row, "auth"), "status") == "unauthenticated" ?
                    "unauthenticated" : Text(row, "status") ?? "unavailable"
            };
            foreach (var model in Items(row, "models"))
            {
                string slug = Text(model, "slug", "id");
                if (slug == null) continue;
                var levels = Items(Field(model, "capabilities"), "optionDescriptors")
                    .Where(d => Text(d, "role") == "reasoning" ||
                        new[] { "reasoningEffort", "thought_level", "effort" }.Contains(Text(d, "id")))
                    .SelectMany(d => Items(d, "options")).Select(v => Text(v, "id"))
                    .Where(v => v != null).Distinct().ToList();
                provider.Models.Add(new Model { Id = slug, Name = Text(model, "name") ?? slug, Reasoning = levels });
            }
            return provider;
        }
    }
}
