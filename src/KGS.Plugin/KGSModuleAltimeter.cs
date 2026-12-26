using System;
using UnityEngine;

namespace KGS.Plugin
{
    /// <summary>Radar altimeter part: reports altitude above terrain
    /// to the telemetry bus while enabled and powered.</summary>
    public class KGSModuleAltimeter : PartModule
    {
        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true,
                  guiName = "Altimeter"),
         UI_Toggle(disabledText = "Off", enabledText = "On",
                   scene = UI_Scene.All, affectSymCounterparts = UI_Scene.None)]
        public bool altimeterEnabled = true;

        [KSPField(guiActive = true, guiName = "Radar Alt",
                  guiUnits = " m", guiFormat = "F2")]
        public double radarAlt;

        // Quantization step set per-part in its .cfg MODULE node
        [KSPField]
        public float accuracy = 1f;

        // EC drain per second while running - scales with accuracy tier
        [KSPField]
        public float ecPerSecond = 0.02f;

        // bandwidth cost per telemetry sample in Mits - more precise
        // instruments produce more data
        [KSPField]
        public float dataMit = 0.8f;

        // logical instrument key for vessel-independent dashboard
        // binding (set per tier in the part cfg)
        [KSPField]
        public string logicalKey = "altimeter.radar";

        // production rate cap - the instrument physically produces at
        // most this many samples per second; logs and bandwidth demand
        // both follow it
        [KSPField(isPersistant = true, guiActive = true,
            guiActiveEditor = true, guiName = "Sample rate"),
         UI_ChooseOption(
            options = new[] { "1", "2", "5", "10", "25", "50" },
            display = new[] { "1 Hz", "2 Hz", "5 Hz", "10 Hz", "25 Hz", "50 Hz" },
            scene = UI_Scene.All)]
        public string sampleRateHz = "50";
        private float rateCached = 50f;
        private string rateCachedFrom = "50";
        private double lastPush = -1e9;
        private string fieldId;
        private bool registered;

        private float SampleRate()
        {
            if (rateCachedFrom != sampleRateHz)
            {
                float r;
                if (!float.TryParse(sampleRateHz, out r) || r <= 0) r = 50f;
                rateCached = r;
                rateCachedFrom = sampleRateHz;
                if (registered) TelemetryBus.SetRate(fieldId, r);
            }
            return rateCached;
        }

        public override void OnStart(StartState state)
        {
            fieldId = "kgs.alt_agl." + part.persistentId.ToString("x8");
        }

        private void FixedUpdate()
        {
            if (!HighLogic.LoadedSceneIsFlight || vessel == null) return;

            if (!altimeterEnabled)
            {
                SetOff();
                return;
            }

            double want = (double)ecPerSecond * TimeWarp.fixedDeltaTime;
            double drawn = part.RequestResource("ElectricCharge", want);
            if (drawn < want * 0.5)
            {
                SetOff();
                return;
            }

            if (!registered)
            {
                TelemetryBus.Register(fieldId, vessel.id.ToString(),
                    "Radar altitude", "m", "number", part.partInfo.title,
                    PrecisionFromAccuracy(), dataMit, logicalKey);
                registered = true;
            }

            // production-rate cap: a slowed instrument simply does not
            // produce new measurements faster than its hardware rate
            double now = Planetarium.GetUniversalTime();
            if (now - lastPush < 1.0 / SampleRate() - 1e-9) return;
            lastPush = now;

            double agl = Math.Max(0.0, vessel.altitude - vessel.terrainAltitude);
            radarAlt = Math.Round(agl / accuracy) * accuracy;
            TelemetryBus.SetValue(fieldId, radarAlt, now);
        }

        // shown in the editor tooltip module-info area, formatted
        // like stock part entries
        public override string GetInfo()
        {
            return "Accuracy: " + accuracy.ToString("0.##") + " m\n"
                + "Packet size: " + dataMit.ToString("0.0") + " Mits\n"
                + "\n<color=orange>Requires:</color>\n- Electric Charge: "
                + ecPerSecond.ToString("0.00") + "/sec.";
        }

        private int PrecisionFromAccuracy()
        {
            if (accuracy >= 1f) return 0;
            // epsilon guards float error: 0.01f is slightly < 0.01 and
            // would otherwise ceil up to 3 decimals
            return Math.Max(0, (int)Math.Ceiling(-Math.Log10(accuracy) - 0.001));
        }

        private void SetOff()
        {
            if (registered)
            {
                TelemetryBus.Unregister(fieldId);
                registered = false;
            }
        }

        private void OnDestroy()
        {
            if (fieldId != null) TelemetryBus.Unregister(fieldId);
        }
    }
}
