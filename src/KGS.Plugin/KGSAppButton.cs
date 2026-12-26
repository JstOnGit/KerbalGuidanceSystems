using KSP.UI.Screens;
using UnityEngine;

namespace KGS.Plugin
{
    /// <summary>AppLauncher toolbar button + settings window:
    /// server on/off, port, localhost/LAN bind, Open Dashboard and
    /// Copy URL buttons.</summary>
    [KSPAddon(KSPAddon.Startup.EveryScene, false)]
    public class KGSAppButton : MonoBehaviour
    {
        private ApplicationLauncherButton button;
        private bool windowVisible;
        private Rect winRect = new Rect(120, 120, 360, 290);
        private const int WinId = 861042;

        private string portField = "7925";
        private string rateField = "5";
        private bool enabledField = true;
        private bool lanField;

        private void Start()
        {
            GameEvents.onGUIApplicationLauncherReady.Add(OnLauncherReady);
            if (ApplicationLauncher.Ready) OnLauncherReady();
            LoadFields();
        }

        private void OnLauncherReady()
        {
            if (button != null) return;
            button = ApplicationLauncher.Instance.AddModApplication(
                () => { windowVisible = true; LoadFields(); },
                () => { windowVisible = false; },
                () => { }, () => { }, () => { }, () => { },
                ApplicationLauncher.AppScenes.FLIGHT
                    | ApplicationLauncher.AppScenes.SPACECENTER
                    | ApplicationLauncher.AppScenes.TRACKSTATION
                    | ApplicationLauncher.AppScenes.VAB
                    | ApplicationLauncher.AppScenes.SPH,
                MakeIcon());
        }

        private void OnDestroy()
        {
            GameEvents.onGUIApplicationLauncherReady.Remove(OnLauncherReady);
            if (button != null && ApplicationLauncher.Instance != null)
                ApplicationLauncher.Instance.RemoveModApplication(button);
            button = null;
        }

        private void LoadFields()
        {
            var s = KGSWebServer.Instance != null
                ? KGSWebServer.Instance.Settings : KGSSettings.Load();
            portField = s.port.ToString();
            rateField = s.telemetryRateHz.ToString(
                System.Globalization.CultureInfo.InvariantCulture);
            enabledField = s.serverEnabled;
            lanField = s.bindLan;
        }

        private void OnGUI()
        {
            if (!windowVisible) return;
            winRect = GUILayout.Window(WinId, winRect, DrawWindow,
                "Kerbal Guidance Systems");
        }

        private void DrawWindow(int id)
        {
            var srv = KGSWebServer.Instance;
            var s = srv != null ? srv.Settings : null;

            GUILayout.BeginVertical();

            enabledField = GUILayout.Toggle(enabledField, "Telemetry server enabled");

            GUILayout.BeginHorizontal();
            GUILayout.Label("Port", GUILayout.Width(50));
            portField = GUILayout.TextField(portField, GUILayout.Width(80));
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label("Dashboard update rate (Hz, 0.1-50)",
                GUILayout.Width(200));
            rateField = GUILayout.TextField(rateField, GUILayout.Width(60));
            GUILayout.EndHorizontal();

            lanField = GUILayout.Toggle(lanField,
                "Allow LAN access (unchecked = localhost only)");

            if (GUILayout.Button("Apply"))
            {
                if (s != null)
                {
                    int p;
                    if (int.TryParse(portField, out p)) s.port = p;
                    float r;
                    if (float.TryParse(rateField,
                            System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture,
                            out r))
                        s.telemetryRateHz = KGSSettings.ClampRate(r);
                    s.serverEnabled = enabledField;
                    s.bindLan = lanField;
                    s.Save();
                    srv.RestartServer();
                }
            }

            // vessel-wide data collection master switch: flips every
            // guidance computer on the active vessel at once
            if (HighLogic.LoadedSceneIsFlight
                && FlightGlobals.ActiveVessel != null)
            {
                GUILayout.Space(8);
                GUILayout.Label("Data collection (all guidance computers):");
                var v = FlightGlobals.ActiveVessel;
                int total = 0, on = 0;
                foreach (Part part in v.parts)
                    foreach (var c in part.FindModulesImplementing<KGSModuleGuidanceComputer>())
                    {
                        total++;
                        if (c.loggingToggle) on++;
                    }
                if (total == 0)
                {
                    GUILayout.Label("  no guidance computer on this vessel");
                }
                else
                {
                    bool master = on == total;
                    bool want = GUILayout.Toggle(master,
                        "  collect data (" + on + "/" + total + " on)");
                    if (want != master)
                        foreach (Part part in v.parts)
                            foreach (var c in part.FindModulesImplementing<KGSModuleGuidanceComputer>())
                                c.loggingToggle = want;
                }
            }

            GUILayout.Space(8);
            string url = srv != null ? srv.DashboardUrl : null;
            GUILayout.Label(url ?? (srv != null ? srv.StatusText : "server not running"));

            GUILayout.BeginHorizontal();
            GUI.enabled = url != null;
            if (GUILayout.Button("Open Dashboard"))
                Application.OpenURL(url);
            if (GUILayout.Button("Copy URL"))
                GUIUtility.systemCopyBuffer = url;
            GUI.enabled = true;
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();
            GUI.DragWindow();
        }

        private static Texture2D MakeIcon()
        {
            const int sz = 38;
            var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
            var px = new Color32[sz * sz];
            var bg = new Color32(0x0d, 0x1b, 0x2a, 0xff);
            var fg = new Color32(0x4a, 0xd4, 0xc2, 0xff);
            for (int y = 0; y < sz; y++)
                for (int x = 0; x < sz; x++)
                {
                    float dx = x - sz / 2f, dy = y - sz / 2f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    px[y * sz + x] = (d > 11 && d < 14) || d < 3 ? fg : bg;
                }
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }
    }
}
