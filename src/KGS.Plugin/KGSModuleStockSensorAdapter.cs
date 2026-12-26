using System;
using System.Collections;
using System.Reflection;
using UnityEngine;

namespace KGS.Plugin
{
    /// <summary>Runtime-injected adapter for stock EnviroSensor parts
    /// (thermometer, barometer, gravimeter, accelerometer). Reads the
    /// sensor's physical quantity and reports it to the telemetry bus.</summary>
    public class KGSModuleStockSensorAdapter : PartModule
    {
        // Power switch - works like the radar altimeter: when off the
        // instrument produces no telemetry; when on it drains EC and
        // stops reporting if the vessel runs out of power.
        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true,
                  guiName = "Sensor"),
         UI_Toggle(disabledText = "Off", enabledText = "On",
                   scene = UI_Scene.All, affectSymCounterparts = UI_Scene.None)]
        public bool telemetryEnabled = true;

        // EC drain per second while running, by sensor type
        // (public: the tooltip annotator shows the same values)
        public const float EcTemp = 0.005f;
        public const float EcPres = 0.005f;
        public const float EcAcc = 0.01f;
        public const float EcGrav = 0.02f;

        // production rate cap - same model as the radar altimeter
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

        private ModuleEnviroSensor sensor;
        private string fieldId;
        private bool registered;
        private bool labeled;
        private bool stockConsumptionKilled;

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
            fieldId = "kgs.stock." + part.persistentId.ToString("x8");
            sensor = part.Modules.GetModule<ModuleEnviroSensor>();
            KillStockConsumption();
        }

        // Stock ModuleEnviroSensor hardcodes its own ElectricCharge
        // input resource in OnLoad (~0.4/min, drained only while the
        // stock readout is active). KGS replaces that model with the
        // constant power-toggle drain above - clear the sensor's input
        // resources so the vessel never pays both prices.
        private void KillStockConsumption()
        {
            if (stockConsumptionKilled || sensor == null) return;
            try
            {
                var rhField = typeof(PartModule).GetField("resHandler",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (rhField == null) return;
                object rh = rhField.GetValue(sensor);
                if (rh == null) return;
                var inputsField = rh.GetType().GetField("inputResources",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                var inputs = inputsField == null
                    ? null : inputsField.GetValue(rh) as IList;
                if (inputs == null) return;
                inputs.Clear();
                stockConsumptionKilled = true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[KGS] failed to neutralize stock sensor"
                    + " resource consumption: " + e.Message);
            }
        }

        private void FixedUpdate()
        {
            if (!HighLogic.LoadedSceneIsFlight || vessel == null) return;

            // runtime-added modules may never get OnStart - lazy init
            if (sensor == null)
            {
                sensor = part.Modules.GetModule<ModuleEnviroSensor>();
                if (sensor == null) return;
                fieldId = "kgs.stock." + part.persistentId.ToString("x8");
            }
            KillStockConsumption();

            // label the power toggle after the instrument, like the
            // altimeter's own toggle ("Thermometer: On/Off" etc.)
            if (!labeled)
            {
                var f = Fields["telemetryEnabled"];
                if (f != null)
                {
                    string name = InstrumentName();
                    if (name != null) f.guiName = name;
                }
                labeled = true;
            }

            if (!telemetryEnabled)
            {
                SetOff();
                return;
            }

            double want = (double)EcRate() * TimeWarp.fixedDeltaTime;
            double drawn = part.RequestResource("ElectricCharge", want);
            if (drawn < want * 0.5)
            {
                SetOff();
                return;
            }

            string label, unit; int prec; double value;
            if (!ReadSensor(out label, out unit, out prec, out value)) return;

            if (!registered)
            {
                TelemetryBus.Register(fieldId, vessel.id.ToString(),
                    label, unit, "number", part.partInfo.title, prec,
                    DataMit(), Key());
                registered = true;
            }
            // production-rate cap: slowed instruments produce no new
            // measurements faster than their hardware rate
            double now = Planetarium.GetUniversalTime();
            if (now - lastPush < 1.0 / SampleRate() - 1e-9) return;
            lastPush = now;

            TelemetryBus.SetValue(fieldId, value, now);
        }

        private bool ReadSensor(out string label, out string unit,
            out int prec, out double value)
        {
            label = null; unit = null; prec = 1; value = 0;
            switch (sensor.sensorType)
            {
                case ModuleEnviroSensor.SensorType.TEMP:
                    // stock thermometer displays the part's own core
                    // temperature in Kelvin (verified in ModuleEnviroSensor IL)
                    label = "Temperature"; unit = "K"; prec = 2;
                    value = part.temperature;
                    return true;
                case ModuleEnviroSensor.SensorType.PRES:
                    label = "Static pressure"; unit = "kPa"; prec = 3;
                    value = vessel.staticPressurekPa;
                    return true;
                case ModuleEnviroSensor.SensorType.ACC:
                    label = "Acceleration"; unit = "g"; prec = 3;
                    value = vessel.geeForce;
                    return true;
                case ModuleEnviroSensor.SensorType.GRAV:
                    // matches stock: gravity at the part's own position
                    label = "Local gravity"; unit = "m/s^2"; prec = 3;
                    value = FlightGlobals.getGeeForceAtPosition(
                        part.transform.position).magnitude;
                    return true;
                default:
                    return false;
            }
        }

        private string Key()
        {
            if (sensor == null) return "sensor.unknown";
            switch (sensor.sensorType)
            {
                case ModuleEnviroSensor.SensorType.TEMP: return "sensor.thermometer";
                case ModuleEnviroSensor.SensorType.PRES: return "sensor.barometer";
                case ModuleEnviroSensor.SensorType.ACC: return "sensor.accelerometer";
                case ModuleEnviroSensor.SensorType.GRAV: return "sensor.gravimeter";
                default: return "sensor.unknown";
            }
        }

        private string InstrumentName()
        {
            switch (sensor.sensorType)
            {
                case ModuleEnviroSensor.SensorType.TEMP: return "Thermometer";
                case ModuleEnviroSensor.SensorType.PRES: return "Barometer";
                case ModuleEnviroSensor.SensorType.ACC: return "Accelerometer";
                case ModuleEnviroSensor.SensorType.GRAV: return "Gravimeter";
                default: return null;
            }
        }

        // bandwidth cost per sample in Mits - accelerometer is
        // heaviest (3 axes), simple scalar sensors are light.
        // static + public: the editor annotator uses the same values
        public static float DataMitForType(ModuleEnviroSensor.SensorType t)
        {
            switch (t)
            {
                case ModuleEnviroSensor.SensorType.TEMP: return 0.4f;
                case ModuleEnviroSensor.SensorType.PRES: return 0.4f;
                case ModuleEnviroSensor.SensorType.ACC: return 1.0f;
                case ModuleEnviroSensor.SensorType.GRAV: return 0.6f;
                default: return 0.5f;
            }
        }

        private float DataMit()
        {
            return DataMitForType(sensor.sensorType);
        }

        private float EcRate()
        {
            switch (sensor.sensorType)
            {
                case ModuleEnviroSensor.SensorType.TEMP: return EcTemp;
                case ModuleEnviroSensor.SensorType.PRES: return EcPres;
                case ModuleEnviroSensor.SensorType.ACC: return EcAcc;
                case ModuleEnviroSensor.SensorType.GRAV: return EcGrav;
                default: return 0f;
            }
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
