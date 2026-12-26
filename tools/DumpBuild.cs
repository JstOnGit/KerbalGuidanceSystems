using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;

class DumpBuild
{
    static string managed;
    static void Main()
    {
        managed = @"D:\KSP\KSP_1.12.5_KGS\KSP_x64_Data\Managed";
        AppDomain.CurrentDomain.AssemblyResolve += ResolveDep;
        var asm = Assembly.LoadFrom(Path.Combine(managed, "Assembly-CSharp.dll"));

        // find methods anywhere that reference AvailablePart.moduleInfos or set ModuleInfo.moduleName
        var miType = asm.GetType("AvailablePart+ModuleInfo");
        var fModuleName = miType.GetField("moduleName");
        int token = fModuleName.MetadataToken;
        foreach (var t in asm.GetTypes())
        {
            MethodInfo[] ms;
            try { ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly); }
            catch { continue; }
            foreach (var m in ms)
            {
                byte[] il;
                try { var b = m.GetMethodBody(); if (b == null) continue; il = b.GetILAsByteArray(); } catch { continue; }
                for (int i = 0; i + 4 < il.Length; i++)
                {
                    int tok = il[i+1] | (il[i+2] << 8) | (il[i+3] << 16) | (il[i+4] << 24);
                    if (tok == token)
                    {
                        Console.WriteLine(t.FullName + "." + m.Name + " refs ModuleInfo.moduleName");
                        break;
                    }
                }
            }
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
