using System.Collections.Generic;
using System.Text;

namespace KGS.Common
{
    /// <summary>One telemetry field as reported to the dashboard.</summary>
    public sealed class FieldDto
    {
        public string id;        // unique id, e.g. "kgs.alt_agl.1a2b3c"
        public string key;       // logical instrument key, e.g.
                                 // "altimeter.radar" - vessel-independent
        public string label;     // human name, e.g. "Radar altitude"
        public string unit;      // "m", "m/s", ...
        public string type;      // "number" | "text" | "bool"
        public string state;     // "active" | "off" | "nodata" | "nolink"
        public string source;    // producing part display name
        public int precision;    // decimals to display for numbers
        public float data;       // Mits per sample - bandwidth cost
        public float rate;       // instrument production rate cap Hz
                                 // (default 50; bandwidth demand uses
                                 // min(rate, selected dashboard rate))
        public double value;     // numeric value (0 for non-numbers)
        public string text;      // text value for non-numbers
        public double t;         // universal time of last write
    }

    public sealed class VesselDto
    {
        public string id;
        public string name;
        public string body;
        public string situation;
    }

    /// <summary>Minimal JSON helpers - enough for our own DTOs.</summary>
    public static class Json
    {
        public static string Esc(string s)
        {
            if (s == null) return "";
            var sb = new StringBuilder(s.Length + 8);
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 32) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        public static string Q(string s) { return "\"" + Esc(s) + "\""; }

        public static string Num(double d)
        {
            if (double.IsNaN(d) || double.IsInfinity(d)) return "null";
            return d.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        }

        public static string Field(FieldDto f)
        {
            var sb = new StringBuilder(160);
            sb.Append("{\"id\":").Append(Q(f.id))
              .Append(",\"key\":").Append(Q(f.key))
              .Append(",\"label\":").Append(Q(f.label))
              .Append(",\"unit\":").Append(Q(f.unit))
              .Append(",\"type\":").Append(Q(f.type))
              .Append(",\"state\":").Append(Q(f.state))
              .Append(",\"source\":").Append(Q(f.source))
              .Append(",\"prec\":").Append(f.precision)
              .Append(",\"data\":").Append(Num(f.data))
              .Append(",\"value\":").Append(Num(f.value))
              .Append(",\"text\":").Append(Q(f.text))
              .Append(",\"t\":").Append(Num(f.t))
              .Append('}');
            return sb.ToString();
        }

        public static string Vessel(VesselDto v)
        {
            if (v == null) return "null";
            return "{\"id\":" + Q(v.id) + ",\"name\":" + Q(v.name)
                 + ",\"body\":" + Q(v.body) + ",\"situation\":" + Q(v.situation) + "}";
        }

        public static string Fields(IList<FieldDto> fields)
        {
            return Fields(fields, null);
        }

        // forceState: when non-null every field is serialized with that
        // state and its value stripped - metadata only, no telemetry.
        // Used when the vessel has no CommNet link: the dashboard can
        // still show which sensors exist (as "--"), but no data flows.
        public static string Fields(IList<FieldDto> fields, string forceState)
        {
            var sb = new StringBuilder(fields.Count * 160 + 8);
            sb.Append('[');
            for (int i = 0; i < fields.Count; i++)
            {
                if (i > 0) sb.Append(',');
                if (forceState == null)
                {
                    sb.Append(Field(fields[i]));
                }
                else
                {
                    FieldDto f = fields[i];
                    sb.Append("{\"id\":").Append(Q(f.id))
                      .Append(",\"key\":").Append(Q(f.key))
                      .Append(",\"label\":").Append(Q(f.label))
                      .Append(",\"unit\":").Append(Q(f.unit))
                      .Append(",\"type\":").Append(Q(f.type))
                      .Append(",\"state\":").Append(Q(forceState))
                      .Append(",\"source\":").Append(Q(f.source))
                      .Append(",\"prec\":").Append(f.precision)
                      .Append(",\"value\":null,\"text\":null,\"t\":0}");
                }
            }
            sb.Append(']');
            return sb.ToString();
        }
    }
}
