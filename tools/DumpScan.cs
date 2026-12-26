using System;
using System.IO;
using System.Reflection;

class DumpScan
{
    static string managed;

    static void Main()
    {
        managed = @"D:\KSP\KSP_1.12.5_KGS\KSP_x64_Data\Managed";
        AppDomain.CurrentDomain.AssemblyResolve += ResolveDep;
        var asm = Assembly.LoadFrom(Path.Combine(managed, "Assembly-CSharp.dll"));

        // find all types with Tooltip in the name
        Console.WriteLine("== tooltip types ==");
        foreach (var t in asm.GetTypes())
            if (t.Name.IndexOf("tooltip", StringComparison.OrdinalIgnoreCase) >= 0)
                Console.WriteLine("  " + t.FullName);

        // find AvailablePart.description consumers assembly-wide
        var ap = asm.GetType("AvailablePart");
        var descField = ap.GetField("description");
        Console.WriteLine("\n== methods reading AvailablePart.description ==");
        foreach (var t in asm.GetTypes())
        {
            MethodInfo[] ms;
            try
            {
                ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                    | BindingFlags.Instance | BindingFlags.Static
                    | BindingFlags.DeclaredOnly);
            }
            catch { continue; }
            foreach (var m in ms)
            {
                byte[] il;
                try
                {
                    var body = m.GetMethodBody();
                    il = body != null ? body.GetILAsByteArray() : null;
                }
                catch { continue; }
                if (il == null) continue;
                if (ReferencesToken(il, m.Module, descField))
                    Console.WriteLine("  " + t.Name + "." + m.Name);
            }
        }
    }

    static bool ReferencesToken(byte[] il, Module mod, MemberInfo target)
    {
        if (target == null) return false;
        int want = target.MetadataToken;
        for (int i = 0; i < il.Length - 4; i++)
        {
            byte op = il[i];
            if (op == 0x28 || op == 0x6F || op == 0x73 || op == 0x7B
                || op == 0x7E || op == 0x7D || op == 0x80)
            {
                if (BitConverter.ToInt32(il, i + 1) == want) return true;
                i += 4;
            }
        }
        return false;
    }

    static Assembly ResolveDep(object s, ResolveEventArgs a)
    {
        var n = new AssemblyName(a.Name).Name + ".dll";
        var p = Path.Combine(managed, n);
        if (File.Exists(p)) return Assembly.LoadFrom(p);
        var fw = Path.Combine(@"C:\Windows\Microsoft.NET\Framework64\v4.0.30319", n);
        if (File.Exists(fw)) return Assembly.LoadFrom(fw);
        return null;
    }
}
