using System.Collections.Generic;
using KGS.Common;
using UnityEngine;

namespace KGS.Plugin
{
    /// <summary>Per-vessel registry of live telemetry fields. Sensor
    /// PartModules register fields and push values; the web server and
    /// (later) guidance computers read snapshots off the same bus.</summary>
    public static class TelemetryBus
    {
        private class Entry
        {
            public string vesselId;
            public FieldDto field;
        }

        private static readonly object Sync = new object();
        private static readonly Dictionary<string, Entry> fields =
            new Dictionary<string, Entry>();

        public static void Register(string fieldId, string vesselId,
            string label, string unit, string type, string source,
            int precision, float dataMit, string key)
        {
            lock (Sync)
            {
                Entry e;
                if (!fields.TryGetValue(fieldId, out e))
                {
                    e = new Entry();
                    e.field = new FieldDto();
                    e.field.id = fieldId;
                    e.field.state = "nodata";
                    e.field.rate = 50f;
                    fields[fieldId] = e;
                }
                e.vesselId = vesselId;
                e.field.label = label;
                e.field.unit = unit;
                e.field.type = type;
                e.field.source = source;
                e.field.precision = precision;
                e.field.data = dataMit;
                e.field.key = key;
            }
        }

        public static void SetValue(string fieldId, double value, double t)
        {
            Entry hit = null;
            lock (Sync)
            {
                Entry e;
                if (fields.TryGetValue(fieldId, out e))
                {
                    e.field.value = value;
                    e.field.t = t;
                    e.field.state = "active";
                    hit = e;
                }
            }
            // onboard logging hook - outside the bus lock since the
            // logger does file IO. Instruments only call this when a
            // new measurement is produced, so log density follows the
            // per-instrument sample rate automatically.
            if (hit != null)
                KGSDataLogger.OnSample(hit.vesselId, hit.field, value, t);
        }

        /// <summary>Instrument production-rate cap in Hz - updated by
        /// producers when the user changes the part's sample rate.</summary>
        public static void SetRate(string fieldId, float rateHz)
        {
            lock (Sync)
            {
                Entry e;
                if (fields.TryGetValue(fieldId, out e))
                    e.field.rate = rateHz;
            }
        }

        public static void Unregister(string fieldId)
        {
            if (fieldId == null) return;
            lock (Sync) { fields.Remove(fieldId); }
        }

        /// <summary>Shallow snapshot of all fields belonging to a vessel.
        /// Callers must treat returned DTOs as read-only.</summary>
        public static List<FieldDto> Snapshot(string vesselId)
        {
            lock (Sync)
            {
                var list = new List<FieldDto>();
                foreach (var e in fields.Values)
                    if (e.vesselId == vesselId) list.Add(e.field);
                return list;
            }
        }

        public static List<FieldDto> AllFields()
        {
            lock (Sync)
            {
                var list = new List<FieldDto>();
                foreach (var e in fields.Values) list.Add(e.field);
                return list;
            }
        }

        public static void Clear()
        {
            lock (Sync) { fields.Clear(); }
        }
    }

    /// <summary>Clears stale registrations each time flight loads;
    /// sensors re-register themselves in OnStart.</summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class TelemetryBusHost : MonoBehaviour
    {
        private void Start()
        {
            TelemetryBus.Clear();
            Debug.Log("[KGS] Telemetry bus ready");
        }
    }
}
