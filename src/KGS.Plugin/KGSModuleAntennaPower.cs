using System;
using UnityEngine;

namespace KGS.Plugin
{
    /// <summary>Runtime-injected power adapter for antennas: any part
    /// carrying a ModuleDataTransmitter (stock or modded) gets a power
    /// toggle that drains EC scaled to the antenna's power rating.
    /// When off, the antenna's CommNet power is zeroed - it no longer
    /// counts toward the vessel's connection, so switching every antenna
    /// off drops the link entirely. The toggle itself works even on
    /// uncommanded vessels (like stock antenna deploy buttons), so an
    /// antenna can always be switched back on.</summary>
    public class KGSModuleAntennaPower : PartModule
    {
        [KSPField(isPersistant = true)]
        public bool antennaOn = true;

        // original antennaPower captured before first zeroing
        [KSPField(isPersistant = true)]
        public double basePower = -1;

        [KSPField(guiActive = true, guiName = "Power draw",
                  guiUnits = " EC/s", guiFormat = "F3")]
        public float ecRateDisplay;

        // Button instead of a UI_Toggle field: KSPEvent supports
        // guiActiveUncommand, so the switch stays usable when the vessel
        // has no connection or crew - otherwise an off antenna could
        // never be turned back on.
        [KSPEvent(guiActive = true, guiActiveUncommand = true,
                  guiName = "Antenna Power: On")]
        public void TogglePower()
        {
            antennaOn = !antennaOn;
        }

        // drain = BaseDrain * sqrt(antennaPower / ReferencePower):
        //   internal pod/probe antennas (5k)  -> 0.001 EC/s (negligible)
        //   Communotron 16 (500k)             -> 0.01  EC/s
        //   HG-5 relay (5M)                   -> 0.032 EC/s
        //   DTS-M1 / RA-2 (2G)                -> 0.063 EC/s
        //   RA-15 (15G)                       -> 0.173 EC/s
        //   88-88 / RA-100 (100G)             -> 0.447 EC/s
        private const double ReferencePower = 500000.0;
        private const double BaseDrain = 0.01;

        // how often the dynamic science bandwidth is recomputed
        private const float BudgetRefreshSec = 0.5f;

        public static double RateForPower(double antennaPower)
        {
            return BaseDrain * Math.Sqrt(antennaPower / ReferencePower);
        }

        private ModuleDataTransmitter transmitter;
        private ModuleDeployablePart deployable;
        private double ecPerSecond = -1;
        private float origInterval = 0.6f;
        private float nextBudgetCheck;
        private string lastLabel;

        private void FixedUpdate()
        {
            if (!HighLogic.LoadedSceneIsFlight) return;

            // runtime-added modules may never get OnStart - lazy init
            if (ecPerSecond < 0)
            {
                transmitter = part.Modules.GetModule<ModuleDataTransmitter>();
                if (transmitter == null) return;
                deployable = part.Modules.GetModule<ModuleDeployablePart>();
                if (basePower < 0) basePower = transmitter.antennaPower;
                ecPerSecond = RateForPower(basePower);
                ecRateDisplay = (float)ecPerSecond;

                // science transmission no longer costs extra EC - the
                // antenna already drains continuously. Its speed is
                // dynamic instead: while transmitting, the packet rate
                // scales to whatever bandwidth telemetry is not using.
                // Original values are read from the part prefab
                // prototype (never modified by us), so re-injection
                // stays idempotent.
                transmitter.packetResourceCost = 0;
                origInterval = transmitter.packetInterval;
                if (part.partInfo != null && part.partInfo.partPrefab != null)
                {
                    var proto = part.partInfo.partPrefab.Modules
                        .GetModule<ModuleDataTransmitter>();
                    if (proto != null) origInterval = proto.packetInterval;
                }
            }

            SyncLabel();

            // enforce the link consequence: an off antenna contributes
            // nothing to CommNet, an on antenna contributes its power
            double want = antennaOn ? basePower : 0.0;
            if (transmitter.antennaPower != want)
                transmitter.antennaPower = want;

            PaceScience();

            if (!antennaOn) return;

            // a retracted antenna cannot transmit in stock CommNet,
            // so it draws nothing either
            if (deployable != null
                && deployable.deployState != ModuleDeployablePart.DeployState.EXTENDED)
                return;

            double need = ecPerSecond * TimeWarp.fixedDeltaTime;
            part.RequestResource("ElectricCharge", need);
        }

        // While a science transmission is running, scale the packet
        // interval so science consumes exactly the bandwidth telemetry
        // is not using (all free capacity, but always at least half).
        // Idle antennas sit at their stock interval.
        private void PaceScience()
        {
            if (!transmitter.IsBusy())
            {
                if (transmitter.packetInterval != origInterval)
                    transmitter.packetInterval = origInterval;
                return;
            }

            if (Time.time < nextBudgetCheck) return;
            nextBudgetCheck = Time.time + BudgetRefreshSec;

            var srv = KGSWebServer.Instance;
            double userHz = srv != null && srv.Settings != null
                ? srv.Settings.telemetryRateHz : 5.0;
            var budget = KGSBandwidth.Compute(vessel, userHz);
            if (budget.scienceAlloc <= 0) return;

            float interval = (float)(transmitter.packetSize / budget.scienceAlloc);
            if (interval > 0.001f)
                transmitter.packetInterval = interval;
        }

        private void SyncLabel()
        {
            string label = "Antenna Power: " + (antennaOn ? "On" : "Off");
            if (label == lastLabel) return;
            var e = Events["TogglePower"];
            if (e != null) e.guiName = label;
            lastLabel = label;
        }
    }
}
