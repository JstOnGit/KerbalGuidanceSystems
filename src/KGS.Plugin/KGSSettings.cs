namespace KGS.Plugin
{
    /// <summary>Mod settings persisted to PluginData/settings.cfg.</summary>
    public class KGSSettings
    {
        public bool serverEnabled = true;
        public int port = 7925;
        public bool bindLan = false;

        // user-selected dashboard update rate in Hz; telemetry
        // transmission to the dashboard is capped at this rate
        // (instruments themselves always sample at 50 Hz for the bus)
        public float telemetryRateHz = 5f;

        public const float MinRateHz = 0.1f;
        public const float MaxRateHz = 50f;

        public static string ConfigPath
        {
            get
            {
                return KSPUtil.ApplicationRootPath
                     + "GameData/KerbalGuidanceSystems/PluginData/settings.cfg";
            }
        }

        public static KGSSettings Load()
        {
            var s = new KGSSettings();
            if (!System.IO.File.Exists(ConfigPath)) return s;

            ConfigNode file = ConfigNode.Load(ConfigPath);
            ConfigNode n = file != null ? file.GetNode("KGS_SETTINGS") : null;
            if (n == null) return s;

            bool b; int i; float f;
            if (bool.TryParse(n.GetValue("enabled") ?? "", out b)) s.serverEnabled = b;
            if (int.TryParse(n.GetValue("port") ?? "", out i)) s.port = i;
            if (bool.TryParse(n.GetValue("bindLan") ?? "", out b)) s.bindLan = b;
            if (float.TryParse(n.GetValue("telemetryRateHz") ?? "",
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out f))
                s.telemetryRateHz = ClampRate(f);
            return s;
        }

        public static float ClampRate(float hz)
        {
            if (hz < MinRateHz) return MinRateHz;
            if (hz > MaxRateHz) return MaxRateHz;
            return hz;
        }

        public void Save()
        {
            var node = new ConfigNode("KGS_SETTINGS");
            node.AddValue("enabled", serverEnabled);
            node.AddValue("port", port);
            node.AddValue("bindLan", bindLan);
            node.AddValue("telemetryRateHz",
                telemetryRateHz.ToString(
                    System.Globalization.CultureInfo.InvariantCulture));
            node.Save(ConfigPath);
        }
    }
}
