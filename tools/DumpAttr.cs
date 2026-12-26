using System;
using System.IO;
using System.Reflection;

class DumpAttr
{
    static string managed;

    static void Main()
    {
        managed = @"D:\KSP\KSP_1.12.5_KGS\KSP_x64_Data\Managed";
        AppDomain.CurrentDomain.AssemblyResolve += ResolveDep;
        var asm = Assembly.LoadFrom(Path.Combine(managed, "Assembly-CSharp.dll"));

        foreach (string tn in new[] { "KSPEvent", "ModuleDataTransmitter" })
        {
            var t = asm.GetType(tn);
            Console.WriteLine("== " + tn + " fields ==");
            foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
                Console.WriteLine("  " + f.FieldType.Name + " " + f.Name);
        }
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
