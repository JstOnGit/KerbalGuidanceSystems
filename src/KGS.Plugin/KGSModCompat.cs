using UnityEngine;

namespace KGS.Plugin
{
    /// <summary>Detects mods that replace or extend the comm/antenna
    /// system. When present they take priority: KGS does not touch
    /// antennas at all.</summary>
    public static class KGSModCompat
    {
        private static readonly string[] antennaConflicts =
        {
            "remotetech", "kerbalism", "antennaconsum"
        };

        private static int suppressed = -1;

        public static bool AntennasSuppressed
        {
            get
            {
                if (suppressed < 0)
                {
                    suppressed = 0;
                    foreach (var a in AssemblyLoader.loadedAssemblies)
                    {
                        string n = a.assembly.GetName().Name.ToLowerInvariant();
                        foreach (string c in antennaConflicts)
                        {
                            if (n.Contains(c))
                            {
                                suppressed = 1;
                                Debug.Log("[KGS] " + a.assembly.GetName().Name
                                    + " detected - antenna power features disabled");
                            }
                        }
                    }
                }
                return suppressed == 1;
            }
        }
    }
}
