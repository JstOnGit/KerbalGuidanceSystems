using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;

class DumpTip
{
    static string managed;

    static void Main()
    {
        managed = @"D:\KSP\KSP_1.12.5_KGS\KSP_x64_Data\Managed";
        AppDomain.CurrentDomain.AssemblyResolve += ResolveDep;
        var asm = Assembly.LoadFrom(Path.Combine(managed, "Assembly-CSharp.dll"));

        foreach (string tn in new[] { "PartListTooltip", "AvailablePart" })
        {
            var t = asm.GetType(tn);
            if (t == null) { Console.WriteLine(tn + " not found"); continue; }
            Console.WriteLine("== " + tn + " methods referencing description ==");
            foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                    | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                var body = m.GetMethodBody();
                if (body == null) continue;
                var il = body.GetILAsByteArray();
                if (ReferencesMember(il, m.Module, "description"))
                    Console.WriteLine("  " + m.Name);
            }
        }
    }

    static bool ReferencesMember(byte[] il, Module mod, string namePart)
    {
        for (int i = 0; i < il.Length - 4; i++)
        {
            byte op = il[i];
            if (op == 0x28 || op == 0x6F || op == 0x73 || op == 0x7B
                || op == 0x7E || op == 0x7D || op == 0x80)
            {
                int token = BitConverter.ToInt32(il, i + 1);
                try
                {
                    var member = mod.ResolveMember(token);
                    if (member != null && member.Name.IndexOf(namePart,
                            StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
                catch { }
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
