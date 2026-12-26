using System;

namespace KGS.Plugin
{
    /// <summary>Computes a vessel's telemetry uplink bandwidth from its
    /// active antennas. Uses the stock antenna speed already in game -
    /// packetSize / packetInterval in Mits/s - read from the prefab
    /// prototypes so KGS's science-transmission slowdown doesn't eat
    /// into the capacity. Antennas powered off (antennaPower zeroed by
    /// KGSModuleAntennaPower) or retracted contribute nothing.
    /// Telemetry frame time = total instrument data / bandwidth, so
    /// more instruments and weaker antennas both slow the update rate.</summary>
    public static class KGSBandwidth
    {
        public static double Capacity(Vessel v)
        {
            if (v == null) return 0;
            double c = 0;
            foreach (Part p in v.parts)
            {
                if (p == null || p.Modules == null) continue;

                ModuleDeployablePart dep = null;
                foreach (var t in p.FindModulesImplementing<ModuleDataTransmitter>())
                {
                    if (t.antennaPower <= 0) continue;

                    if (dep == null)
                        dep = p.Modules.GetModule<ModuleDeployablePart>();
                    if (dep != null
                        && dep.deployState != ModuleDeployablePart.DeployState.EXTENDED)
                        continue;

                    float interval = t.packetInterval;
                    float size = t.packetSize;
                    if (p.partInfo != null && p.partInfo.partPrefab != null)
                    {
                        var proto = p.partInfo.partPrefab.Modules
                            .GetModule<ModuleDataTransmitter>();
                        if (proto != null)
                        {
                            interval = proto.packetInterval;
                            size = proto.packetSize;
                        }
                    }
                    if (interval > 0) c += size / interval;
                }
            }
            return c;
        }

        /// <summary>Result of the bandwidth allocation for one vessel.</summary>
        public class Budget
        {
            public double capacity;      // total Mits/s of active antennas
            public double frameData;     // Mits per full telemetry frame
            public double telemetryHz;   // effective telemetry update rate
            public double scienceAlloc;  // Mits/s available to science
            public bool scienceActive;   // a transmission is running
        }

        /// <summary>Bandwidth sharing rules:
        /// - telemetry demand = frameData x user-selected rate, never
        ///   transmitted faster than that rate
        /// - while science transmits, telemetry may use at most half
        ///   the capacity (science is guaranteed its half)
        /// - science gets ALL bandwidth telemetry is not using
        /// Instruments themselves still sample at 50 Hz on the bus -
        /// only transmission to the dashboard is rate-limited.</summary>
        public static Budget Compute(Vessel v, double userHz)
        {
            var b = new Budget();
            b.capacity = Capacity(v);
            b.scienceActive = ScienceTransmitting(v);

            if (v != null)
                foreach (var f in TelemetryBus.Snapshot(v.id.ToString()))
                    b.frameData += f.data;

            double telemetryCap = b.scienceActive
                ? b.capacity / 2 : b.capacity;
            // demand weights each instrument by its own production
            // cap: slowed instruments cost proportionally less
            double demand = 0;
            if (v != null)
                foreach (var f in TelemetryBus.Snapshot(v.id.ToString()))
                    demand += f.data * Math.Min(
                        f.rate > 0 ? f.rate : 50f, (float)userHz);
            double fullDemand = b.frameData * userHz;
            double telemetryBw = demand < telemetryCap ? demand : telemetryCap;

            // effective dashboard rate, scaled by how much of the
            // full-rate demand the budget can serve
            b.telemetryHz = fullDemand > 0
                ? userHz * (telemetryBw / (demand > 0 ? demand : 1))
                : userHz;
            if (b.telemetryHz > userHz) b.telemetryHz = userHz;
            b.scienceAlloc = b.scienceActive
                ? b.capacity - telemetryBw : 0;
            return b;
        }

        public static bool ScienceTransmitting(Vessel v)
        {
            if (v == null) return false;
            foreach (Part p in v.parts)
            {
                if (p == null || p.Modules == null) continue;
                foreach (var t in p.FindModulesImplementing<ModuleDataTransmitter>())
                    if (t.IsBusy()) return true;
                // playback transmission of stored logs consumes the
                // science bandwidth share - same region, same rules
                foreach (var c in p.FindModulesImplementing<KGSModuleGuidanceComputer>())
                    if (KGSDataLogger.PlaybackActive(c.part.persistentId))
                        return true;
            }
            return false;
        }
    }
}
