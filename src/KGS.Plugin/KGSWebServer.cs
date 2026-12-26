using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using KGS.Common;
using UnityEngine;

namespace KGS.Plugin
{
    /// <summary>Embedded HTTP server: serves the dashboard files and
    /// /api/* JSON endpoints. Hand-rolled minimal HTTP on TcpListener -
    /// no HttpListener (avoids admin/URL-ACL requirements). Lives for
    /// the whole game session via KSPAddon(Instantly, once).</summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public class KGSWebServer : MonoBehaviour
    {
        public static KGSWebServer Instance { get; private set; }
        public KGSSettings Settings { get; private set; }
        public int BoundPort { get; private set; }
        public bool Running { get; private set; }
        public string StatusText { get; private set; }

        private const int PortScanRange = 50;
        private TcpListener listener;
        private Thread acceptThread;
        private volatile bool stop;
        private string webRoot;

        private void Awake()
        {
            Instance = this;
            DontDestroyOnLoad(gameObject);
            webRoot = Path.Combine(KSPUtil.ApplicationRootPath,
                "GameData/KerbalGuidanceSystems/WebUI");
            Settings = KGSSettings.Load();
            if (Settings.serverEnabled) StartServer();
            else StatusText = "disabled in settings.cfg";
            // game-event wiring must NEVER be allowed to kill the
            // server: instance-method handlers (static delegates make
            // KSP's EventData throw), isolated in their own try/catch
            try
            {
                GameEvents.onVesselRecovered.Add(OnVesselRecoveredFwd);
                GameEvents.onGameStateSave.Add(OnSaveFwd);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[KGS] failed to hook game events"
                    + " (recovery release disabled): " + ex.Message);
            }
        }

        private void OnVesselRecoveredFwd(ProtoVessel pv, bool quick)
        {
            KGSDataLogger.OnVesselRecovered(pv, quick);
        }

        private void OnSaveFwd(ConfigNode node)
        {
            KGSDataLogger.OnSave(node);
        }

        public void StartServer()
        {
            StopServer();
            BoundPort = 0;
            IPAddress addr = Settings.bindLan ? IPAddress.Any : IPAddress.Loopback;

            for (int i = 0; i <= PortScanRange; i++)
            {
                try
                {
                    listener = new TcpListener(addr, Settings.port + i);
                    listener.Start();
                    BoundPort = Settings.port + i;
                    break;
                }
                catch (SocketException) { }
            }

            if (BoundPort == 0)
            {
                StatusText = "no free port " + Settings.port + "-"
                           + (Settings.port + PortScanRange);
                Debug.LogWarning("[KGS] " + StatusText);
                return;
            }

            stop = false;
            acceptThread = new Thread(AcceptLoop) { IsBackground = true };
            acceptThread.Start();
            Running = true;
            StatusText = "http://" + (Settings.bindLan ? LocalIp() : "localhost")
                       + ":" + BoundPort;
            Debug.Log("[KGS] dashboard at " + StatusText);
        }

        public void StopServer()
        {
            Running = false;
            stop = true;
            try { if (listener != null) listener.Stop(); } catch { }
            try { if (acceptThread != null) acceptThread.Join(500); } catch { }
            StatusText = "stopped";
        }

        public void RestartServer()
        {
            StopServer();
            if (Settings.serverEnabled) StartServer();
        }

        public string DashboardUrl
        {
            get
            {
                return BoundPort == 0 ? null
                    : "http://" + (Settings.bindLan ? LocalIp() : "localhost")
                    + ":" + BoundPort + "/";
            }
        }

        private void OnDestroy()
        {
            Debug.LogWarning("[KGS] web server object destroyed - stopping");
            StopServer();
        }

        private void AcceptLoop()
        {
            while (!stop)
            {
                TcpClient client;
                try { client = listener.AcceptTcpClient(); }
                catch { break; }
                new Thread(() => HandleClient(client)) { IsBackground = true }.Start();
            }
        }

        // ---- HTTP plumbing -------------------------------------------------

        private void HandleClient(TcpClient client)
        {
            try
            {
                client.ReceiveTimeout = 3000;
                client.SendTimeout = 3000;
                string header = ReadRequestHeader(client.GetStream());
                if (header == null) return;
                var query = new string[1];
                string path = ParseGetPath(header, query);
                if (path == null)
                {
                    Send(client, 405, "text/plain", "method not allowed");
                    return;
                }
                Route(client, path, query[0]);
            }
            catch { }
            finally { try { client.Close(); } catch { } }
        }

        private static string ReadRequestHeader(NetworkStream s)
        {
            var buf = new byte[8192];
            int total = 0;
            while (total < buf.Length)
            {
                int n;
                try { n = s.Read(buf, total, buf.Length - total); }
                catch { return null; }
                if (n <= 0) return null;
                total += n;
                string text = Encoding.ASCII.GetString(buf, 0, total);
                if (text.IndexOf("\r\n\r\n", StringComparison.Ordinal) >= 0)
                    return text;
            }
            return null;
        }

        private static string ParseGetPath(string header)
        {
            return ParseGetPath(header, null);
        }

        private static string ParseGetPath(string header, string[] query)
        {
            int end = header.IndexOf('\n');
            string line = (end < 0 ? header : header.Substring(0, end)).Trim();
            string[] parts = line.Split(' ');
            if (parts.Length < 2 || parts[0] != "GET") return null;
            string raw = parts[1];
            int q = raw.IndexOf('?');
            if (q >= 0)
            {
                if (query != null && query.Length > 0)
                    query[0] = raw.Substring(q + 1);
                raw = raw.Substring(0, q);
            }
            return Uri.UnescapeDataString(raw);
        }

        private void Route(TcpClient client, string path, string query)
        {
            if (path == "/api/telemetry")
                Send(client, 200, "application/json", BuildTelemetryJson());
            else if (path == "/api/rate")
                Send(client, 200, "application/json", HandleRate(query));
            else if (path == "/api/fields")
                Send(client, 200, "application/json", BuildFieldsJson());
            else if (path == "/api/catalog")
                Send(client, 200, "application/json", BuildCatalogJson());
            else if (path == "/api/vessel")
                Send(client, 200, "application/json", BuildVesselJson());
            else
                ServeStatic(client, path);
        }

        private void ServeStatic(TcpClient client, string path)
        {
            if (path == "/" || path == "") path = "/index.html";
            if (path.Contains("..")) { Send(client, 403, "text/plain", "forbidden"); return; }

            string file = Path.Combine(webRoot, path.TrimStart('/').Replace('/', '\\'));
            if (!File.Exists(file)) { Send(client, 404, "text/plain", "not found"); return; }
            Send(client, 200, MimeFor(file), File.ReadAllBytes(file));
        }

        private static string MimeFor(string file)
        {
            switch (Path.GetExtension(file).ToLowerInvariant())
            {
                case ".html": return "text/html; charset=utf-8";
                case ".js": return "text/javascript; charset=utf-8";
                case ".css": return "text/css; charset=utf-8";
                case ".json": return "application/json";
                case ".png": return "image/png";
                case ".svg": return "image/svg+xml";
                case ".ico": return "image/x-icon";
                default: return "application/octet-stream";
            }
        }

        private static void Send(TcpClient client, int code, string mime, string body)
        {
            Send(client, code, mime, Encoding.UTF8.GetBytes(body));
        }

        private static void Send(TcpClient client, int code, string mime, byte[] body)
        {
            string reason = code == 200 ? "OK" : code == 404 ? "Not Found" : "Error";
            string head = "HTTP/1.1 " + code + " " + reason + "\r\n"
                        + "Content-Type: " + mime + "\r\n"
                        + "Content-Length: " + body.Length + "\r\n"
                        + "Cache-Control: no-store\r\n"
                        + "Connection: close\r\n\r\n";
            var stream = client.GetStream();
            byte[] headBytes = Encoding.ASCII.GetBytes(head);
            stream.Write(headBytes, 0, headBytes.Length);
            stream.Write(body, 0, body.Length);
        }

        // ---- API payloads --------------------------------------------------

        private string BuildVesselJson()
        {
            return Json.Vessel(CurrentVessel());
        }

        // static catalog of every logical instrument type KGS knows -
        // vessel-independent, so the dashboard picker can offer all
        // widgets even with no vessel or no link
        private static string BuildCatalogJson()
        {
            return "["
                + Cat("altimeter.basic", "Radar altitude", "m", 0, "Basic Radar") + ","
                + Cat("altimeter.radar", "Radar altitude", "m", 1, "Radar Altimeter") + ","
                + Cat("altimeter.advanced", "Radar altitude", "m", 2, "Advanced Radar") + ","
                + Cat("sensor.thermometer", "Temperature", "K", 1, "Thermometer") + ","
                + Cat("sensor.barometer", "Static pressure", "kPa", 2, "Barometer") + ","
                + Cat("sensor.accelerometer", "Acceleration", "g", 2, "Accelerometer") + ","
                + Cat("sensor.gravimeter", "Local gravity", "m/s^2", 2, "Gravimeter")
                + "]";
        }

        private static string Cat(string key, string label, string unit,
            int prec, string source)
        {
            return "{\"key\":" + Json.Q(key) + ",\"label\":" + Json.Q(label)
                + ",\"unit\":" + Json.Q(unit) + ",\"prec\":" + prec
                + ",\"source\":" + Json.Q(source) + "}";
        }

        private string BuildFieldsJson()
        {
            Vessel v = ActiveVessel();
            return Json.Fields(v == null
                ? new List<FieldDto>()
                : TelemetryBus.Snapshot(v.id.ToString()));
        }

        // bandwidth model: every instrument costs data per sample and
        // all active fields share the vessel's antenna bandwidth
        // (stock packetSize/packetInterval). One full telemetry frame
        // takes frameData/bandwidth seconds, so more instruments or
        // weaker antennas mean slower updates. A running science
        // transmission halves the share left for telemetry.
        private readonly object cacheLock = new object();
        private string cachedTelemetry;
        private string cachedVesselId;
        private DateTime cachedAtReal;
        private const double MaxFrameSec = 10.0;

        // GET /api/rate          -> {"hz":N} current user-selected rate
        // GET /api/rate?hz=20    -> clamps to 0.1..50, persists, applies
        private string HandleRate(string query)
        {
            if (query != null)
            {
                foreach (string pair in query.Split('&'))
                {
                    var kv = pair.Split('=');
                    if (kv.Length == 2 && kv[0] == "hz")
                    {
                        float hz;
                        if (float.TryParse(kv[1],
                                System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture,
                                out hz))
                        {
                            Settings.telemetryRateHz = KGSSettings.ClampRate(hz);
                            Settings.Save();
                            // drop the pacing cache so the new rate
                            // applies immediately
                            lock (cacheLock) { cachedTelemetry = null; }
                        }
                    }
                }
            }
            return "{\"hz\":" + Json.Num(Settings.telemetryRateHz) + "}";
        }

        private string BuildTelemetryJson()
        {
            Vessel v = ActiveVessel();
            VesselDto dto = CurrentVessel();
            if (v == null)
            {
                return "{\"t\":" + Json.Num(Ut())
                     + ",\"status\":\"no_vessel\",\"vessel\":null,\"fields\":[]}";
            }

            // telemetry requires a real CommNet connection - crew aboard
            // does not substitute, and no link means no data crosses at
            // all: fields go out as stripped metadata in "nolink" state,
            // always fresh, never cached
            bool linked = v.Connection != null && v.Connection.IsConnected;
            string status = linked ? "ok" : "nolink";
            string vid = v.id.ToString();

            double rate = 0;
            double hz = 0;
            if (linked)
            {
                var budget = KGSBandwidth.Compute(v, Settings.telemetryRateHz);
                hz = budget.telemetryHz;
                if (hz > 0)
                {
                    rate = Math.Min(MaxFrameSec, 1.0 / hz);
                    lock (cacheLock)
                    {
                        if (cachedTelemetry != null && cachedVesselId == vid
                            && (DateTime.UtcNow - cachedAtReal).TotalSeconds < rate)
                            return cachedTelemetry;
                    }
                }
            }

            var snap = TelemetryBus.Snapshot(vid);

            // a freshly produced frame IS a transmission event: log it
            // into the mission online logs of recording computers
            if (linked)
                KGSDataLogger.LogOnlineFrame(vid, snap, v.missionTime);

            string fieldsJson = linked
                ? Json.Fields(snap)
                : Json.Fields(snap, "nolink");

            var sb = new StringBuilder(512);
            sb.Append("{\"t\":").Append(Json.Num(Ut()))
              .Append(",\"status\":").Append(Json.Q(status))
              .Append(",\"rate\":").Append(Json.Num(rate))
              .Append(",\"hz\":").Append(Json.Num(hz))
              .Append(",\"vessel\":").Append(Json.Vessel(dto))
              .Append(",\"fields\":").Append(fieldsJson)
              .Append('}');
            string json = sb.ToString();

            if (linked)
            {
                lock (cacheLock)
                {
                    cachedTelemetry = json;
                    cachedVesselId = vid;
                    cachedAtReal = DateTime.UtcNow;
                }
            }
            return json;
        }

        private static Vessel ActiveVessel()
        {
            if (HighLogic.LoadedScene != GameScenes.FLIGHT) return null;
            return FlightGlobals.ActiveVessel;
        }

        private VesselDto CurrentVessel()
        {
            Vessel v = ActiveVessel();
            if (v == null) return null;
            return new VesselDto
            {
                id = v.id.ToString(),
                name = v.vesselName,
                body = v.mainBody != null ? v.mainBody.bodyName : "",
                situation = v.situation.ToString()
            };
        }

        private static double Ut() { return Planetarium.GetUniversalTime(); }

        private static string LocalIp()
        {
            try
            {
                foreach (var a in Dns.GetHostAddresses(Dns.GetHostName()))
                    if (a.AddressFamily == AddressFamily.InterNetwork)
                        return a.ToString();
            }
            catch { }
            return "localhost";
        }
    }
}
