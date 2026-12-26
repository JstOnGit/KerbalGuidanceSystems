using UnityEngine;

namespace KGS.Plugin
{
    /// <summary>Patches editor tooltip module-info entries so stock
    /// parts show truthful KGS costs in the right-hand info sections.
    ///
    /// ModuleInfo layout (hard-won knowledge): primaryInfo is the
    /// brief text merged into the LEFT stats box; info is the
    /// detailed text of the RIGHT-hand section. We only ever touch
    /// "info".
    ///
    ///   - antennas: prefab packetResourceCost is zeroed and the
    ///     transmitter section REGENERATED from the prototype,
    ///     dropping the stale "When Transmitting: Requires" stock
    ///     text; the continuous KGS power draw is appended in stock
    ///     Requires format
    ///   - stock sensors: packet size + power draw appended to the
    ///     sensor section in the same format
    ///
    /// KGS's own parts implement GetInfo natively instead.
    /// Skipped for antennas when a comm-overhaul mod takes priority.</summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class KGSPartInfoAnnotator : MonoBehaviour
    {
        private bool done;

        private void Update()
        {
            if (done) return;
            if (PartLoader.LoadedPartsList == null
                || PartLoader.LoadedPartsList.Count == 0) return;
            done = true;

            bool suppressAntennas = KGSModCompat.AntennasSuppressed;

            int antennas = 0, instruments = 0;
            foreach (AvailablePart ap in PartLoader.LoadedPartsList)
            {
                if (ap == null || ap.partPrefab == null) continue;

                if (!suppressAntennas)
                {
                    var t = ap.partPrefab.Modules
                        .GetModule<ModuleDataTransmitter>();
                    if (t != null && PatchAntenna(ap, t)) antennas++;
                }

                var env = ap.partPrefab.Modules.GetModule<ModuleEnviroSensor>();
                if (env != null && PatchSensor(ap, env)) instruments++;
            }
            Debug.Log("[KGS] tooltip info patched: " + antennas
                + " antennas, " + instruments + " instruments");
        }

        private static bool PatchAntenna(
            AvailablePart ap, ModuleDataTransmitter proto)
        {
            // science is free under KGS - zero the cost on the
            // prototype BEFORE regenerating so the stale per-second
            // transmission charge disappears
            proto.packetResourceCost = 0;

            string fresh = null;
            try { fresh = proto.GetInfo(); } catch { }
            if (fresh != null)
            {
                // cut the stock "When Transmitting / Requires" block
                // entirely - KGS replaces it with the constant-draw
                // Requires line appended below
                int wt = fresh.IndexOf("When Transmitting");
                if (wt >= 0) fresh = fresh.Substring(0, wt).TrimEnd();
            }

            double rate = KGSModuleAntennaPower.RateForPower(proto.antennaPower);
            string requires = "\n\n<color=orange>Requires:</color>\n- Electric Charge: "
                + rate.ToString("0.000") + "/sec.";

            for (int i = 0; i < ap.moduleInfos.Count; i++)
            {
                var mi = ap.moduleInfos[i];
                bool isTransmitter =
                    mi.moduleName == "ModuleDataTransmitter"
                    || (mi.info != null && mi.info.Contains("Antenna Rating"));
                if (!isTransmitter) continue;

                mi.info = (fresh != null ? fresh : mi.info) + requires;
                return true;
            }

            // no stock section found (unusual) - create our own
            AddSection(ap, "Data Transmitter",
                (fresh != null ? fresh + requires :
                    "<color=orange>Requires:</color>\n- Electric Charge: "
                    + rate.ToString("0.000") + "/sec."));
            return true;
        }

        private static bool PatchSensor(
            AvailablePart ap, ModuleEnviroSensor proto)
        {
            float d = KGSModuleStockSensorAdapter.DataMitForType(proto.sensorType);
            float ec = EcForType(proto.sensorType);
            // the stock sensor section is nothing but its (now dead)
            // hardcoded EC consumption line - replace it wholesale
            // with the KGS costs. moduleName holds the printable
            // title ("Enviro Sensor"), not the class name.
            string ours =
                "Packet size: " + d.ToString("0.0") + " Mits"
                + "\n\n<color=orange>Requires:</color>\n- Electric Charge: "
                + ec.ToString("0.000") + "/sec.";

            for (int i = 0; i < ap.moduleInfos.Count; i++)
            {
                var mi = ap.moduleInfos[i];
                if (mi.moduleName == null
                    || !mi.moduleName.Contains("Sensor")) continue;
                mi.info = ours;
                return true;
            }

            // sensors often have no visible info section of their own
            // (the experiment module provides it) - add one
            string name;
            switch (proto.sensorType)
            {
                case ModuleEnviroSensor.SensorType.TEMP: name = "Thermometer"; break;
                case ModuleEnviroSensor.SensorType.PRES: name = "Barometer"; break;
                case ModuleEnviroSensor.SensorType.ACC: name = "Accelerometer"; break;
                case ModuleEnviroSensor.SensorType.GRAV: name = "Gravimeter"; break;
                default: name = "Sensor"; break;
            }
            AddSection(ap, name,
                "Packet size: " + d.ToString("0.0") + " Mits"
                + "\n\n<color=orange>Requires:</color>\n- Electric Charge: "
                + ec.ToString("0.000") + "/sec.");
            return true;
        }

        private static void AddSection(
            AvailablePart ap, string displayName, string info)
        {
            foreach (var existing in ap.moduleInfos)
                if (existing.moduleDisplayName == displayName
                    && existing.info != null && existing.info.Contains("Requires"))
                    return; // already patched

            var mi = new AvailablePart.ModuleInfo();
            mi.moduleName = "KGS" + displayName.Replace(" ", "");
            mi.moduleDisplayName = displayName;
            mi.primaryInfo = "";
            mi.info = info;
            ap.moduleInfos.Add(mi);
        }

        private static float EcForType(ModuleEnviroSensor.SensorType t)
        {
            switch (t)
            {
                case ModuleEnviroSensor.SensorType.TEMP: return KGSModuleStockSensorAdapter.EcTemp;
                case ModuleEnviroSensor.SensorType.PRES: return KGSModuleStockSensorAdapter.EcPres;
                case ModuleEnviroSensor.SensorType.ACC: return KGSModuleStockSensorAdapter.EcAcc;
                case ModuleEnviroSensor.SensorType.GRAV: return KGSModuleStockSensorAdapter.EcGrav;
                default: return KGSModuleStockSensorAdapter.EcAcc;
            }
        }
    }
}
