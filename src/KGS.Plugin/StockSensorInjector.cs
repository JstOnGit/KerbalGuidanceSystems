using UnityEngine;

namespace KGS.Plugin
{
    /// <summary>Injects KGS adapters onto live parts at runtime:
    /// KGSModuleStockSensorAdapter for parts with a stock ModuleEnviroSensor,
    /// KGSModuleAntennaPower for anything carrying a ModuleDataTransmitter
    /// (stock or modded). Runs per-instance at vessel load/spawn -
    /// no ModuleManager dependency.</summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class StockSensorInjector : MonoBehaviour
    {
        private void Start()
        {
            GameEvents.onFlightReady.Add(OnFlightReady);
            GameEvents.onVesselLoaded.Add(OnVessel);
            GameEvents.onVesselGoOffRails.Add(OnVessel);
            GameEvents.onVesselPartCountChanged.Add(OnVessel);
        }

        private void OnDestroy()
        {
            GameEvents.onFlightReady.Remove(OnFlightReady);
            GameEvents.onVesselLoaded.Remove(OnVessel);
            GameEvents.onVesselGoOffRails.Remove(OnVessel);
            GameEvents.onVesselPartCountChanged.Remove(OnVessel);
        }

        private void OnFlightReady()
        {
            // the active vessel may have loaded before our handlers
            // were registered - inject all currently loaded vessels
            foreach (Vessel v in FlightGlobals.Vessels)
                Inject(v);
        }

        private void OnVessel(Vessel v)
        {
            Inject(v);
        }

        private void Inject(Vessel v)
        {
            if (v == null) return;
            foreach (Part p in v.parts)
            {
                if (p == null || p.Modules == null) continue;

                if (p.Modules.GetModule<ModuleEnviroSensor>() != null
                    && p.Modules.GetModule<KGSModuleStockSensorAdapter>() == null)
                {
                    TryAdd(p, "KGSModuleStockSensorAdapter");
                }

                if (!KGSModCompat.AntennasSuppressed
                    && p.Modules.GetModule<ModuleDataTransmitter>() != null
                    && p.Modules.GetModule<KGSModuleAntennaPower>() == null)
                {
                    TryAdd(p, "KGSModuleAntennaPower");
                }
            }
        }

        private static void TryAdd(Part p, string moduleName)
        {
            try
            {
                p.AddModule(moduleName);
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[KGS] " + moduleName + " inject failed on "
                    + p.partInfo.title + ": " + e.Message);
            }
        }
    }
}
