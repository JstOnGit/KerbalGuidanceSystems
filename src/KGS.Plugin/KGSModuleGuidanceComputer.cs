using System;
using UnityEngine;

namespace KGS.Plugin
{
    /// <summary>Guidance computer part module. M1.5: a data recorder -
    /// instruments on the vessel are logged into onboard memory while
    /// logging is on and the computer is powered. Memory is a hard
    /// physical limit: recording stops when full; memory is freed by
    /// erasing, by playback transmission, or released entirely on
    /// vessel recovery. Becomes the actual compute part in M3.</summary>
    public class KGSModuleGuidanceComputer : PartModule
    {
        // ---------- cfg tuning (per tier) ----------
        [KSPField] public float memoryMB = 8f;
        [KSPField] public float ecPerSecond = 0.02f;

        // ---------- persisted state ----------
        [KSPField(isPersistant = true)]
        public string missionName = "";
        [KSPField(isPersistant = true)]
        public double memoryUsedBytes;

        [KSPField(isPersistant = true, guiActive = true,
            guiActiveEditor = true, guiName = "Computer"),
         UI_Toggle(disabledText = "Off", enabledText = "On",
             scene = UI_Scene.All)]
        public bool computerOn = true;

        [KSPField(isPersistant = true, guiActive = true,
            guiActiveEditor = false, guiName = "Data logging"),
         UI_Toggle(disabledText = "Off", enabledText = "On",
             scene = UI_Scene.Flight)]
        public bool loggingToggle;

        // live status displays
        [KSPField(guiActive = true, guiActiveEditor = false,
            guiName = "Mission")]
        public string missionDisplay = "-";

        [KSPField(guiActive = true, guiActiveEditor = false,
            guiName = "Memory")]
        public string memoryDisplay = "";

        // transient
        public bool memoryFull;
        private bool powered = true;
        private bool renameOpen;
        private Rect renameRect = new Rect(200, 200, 320, 90);
        private string renameText = "";

        public bool IsRecording()
        {
            return computerOn && powered && loggingToggle
                && !string.IsNullOrEmpty(missionName) && !memoryFull;
        }

        public override void OnStart(StartState state)
        {
            if (HighLogic.LoadedSceneIsFlight)
            {
                KGSDataLogger.RegisterComputer(this);
                // reconcile the persisted memory counter with the
                // actual bytes on disk - covers crashes and manual edits
                double actual = KGSDataLogger.CacheBytes(part.persistentId);
                if (Math.Abs(actual - memoryUsedBytes) > 64)
                    memoryUsedBytes = actual;
                memoryFull = memoryUsedBytes >= memoryMB * 1000000.0;
            }
            else
            {
                missionDisplay = string.IsNullOrEmpty(missionName)
                    ? "(unnamed)" : missionName;
            }
        }

        public override void OnStartFinished(StartState state)
        {
            var f = Fields["missionDisplay"];
            if (f != null) f.guiActiveEditor = true;
        }

        private void OnDestroy()
        {
            if (HighLogic.LoadedSceneIsFlight)
                KGSDataLogger.UnregisterComputer(this);
        }

        private void FixedUpdate()
        {
            if (!HighLogic.LoadedSceneIsFlight || vessel == null) return;

            if (!computerOn)
            {
                powered = false;
                UpdateDisplays();
                return;
            }

            double want = (double)ecPerSecond * TimeWarp.fixedDeltaTime;
            double drawn = part.RequestResource("ElectricCharge", want);
            powered = drawn >= want * 0.5;

            // playback transmission - shares the science bandwidth pool
            if (KGSDataLogger.PlaybackActive(part.persistentId))
            {
                bool linked = vessel.connection != null
                    && vessel.connection.IsConnected;
                if (!powered || !linked)
                {
                    // stall, do not cancel: resume when conditions return
                }
                else
                {
                    float userHz = 5f;
                    if (KGSWebServer.Instance != null)
                        userHz = KGSWebServer.Instance.Settings.telemetryRateHz;
                    var budget = KGSBandwidth.Compute(vessel, userHz);
                    double alloc = budget.scienceAlloc;
                    // stock science transmissions share the pool
                    // evenly with playback (scienceActive alone would
                    // always be true here - playback itself sets it)
                    if (StockScienceBusy(vessel)) alloc *= 0.5;
                    if (alloc > 0)
                        KGSDataLogger.TickPlayback(this, alloc,
                            TimeWarp.fixedDeltaTime);
                }
            }

            UpdateDisplays();
        }

        private static bool StockScienceBusy(Vessel v)
        {
            foreach (Part p in v.parts)
            {
                if (p == null || p.Modules == null) continue;
                foreach (var t in p.FindModulesImplementing<ModuleDataTransmitter>())
                    if (t.IsBusy()) return true;
            }
            return false;
        }

        private void UpdateDisplays()
        {
            missionDisplay = string.IsNullOrEmpty(missionName)
                ? "(unnamed)" : missionName;
            double usedMb = memoryUsedBytes / 1000000.0;
            memoryDisplay = usedMb.ToString("0.0") + " / "
                + memoryMB.ToString("0") + " MB"
                + (memoryFull ? "  FULL" : "");
        }

        // ---------- PAW buttons ----------

        [KSPEvent(guiActive = true, guiActiveEditor = true,
            guiName = "Rename mission")]
        public void RenameEvent()
        {
            renameText = missionName;
            renameOpen = true;
        }

        [KSPEvent(guiActive = true, guiActiveEditor = false,
            guiName = "Erase stored data")]
        public void EraseEvent()
        {
            KGSDataLogger.Erase(this);
        }

        [KSPEvent(guiActive = true, guiActiveEditor = false,
            guiName = "Transmit stored data")]
        public void PlaybackEvent()
        {
            uint pid = part.persistentId;
            if (KGSDataLogger.PlaybackActive(pid))
                KGSDataLogger.StopPlayback(pid);
            else
                KGSDataLogger.StartPlayback(this);
        }

        // tiny IMGUI rename popup - stock PAW fields are not editable,
        // so this is the simplest honest text input available
        private void OnGUI()
        {
            if (!renameOpen) return;
            if (!HighLogic.LoadedSceneIsFlight
                && !HighLogic.LoadedSceneIsEditor) return;
            renameRect = GUILayout.Window(
                GetInstanceID(), renameRect, RenameWindow,
                "Mission name");
        }

        private void RenameWindow(int id)
        {
            GUILayout.BeginVertical();
            renameText = GUILayout.TextField(renameText, 64);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("OK"))
            {
                missionName = renameText.Trim();
                // renamed computer starts a fresh cache identity: meta
                // follows the new name on next write
                renameOpen = false;
            }
            if (GUILayout.Button("Cancel"))
                renameOpen = false;
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
            GUI.DragWindow();
        }

        // editor tooltip module-info
        public override string GetInfo()
        {
            return "Memory: " + memoryMB.ToString("0") + " MB\n"
                + "\n<color=orange>Requires:</color>\n- Electric Charge: "
                + ecPerSecond.ToString("0.00") + "/sec.";
        }
    }
}
