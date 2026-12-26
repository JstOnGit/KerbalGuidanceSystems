using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;

// Properly decode ModuleEnviroSensor.FixedUpdate IL to see exactly what
// the stock thermometer reads.
class DumpSensor
{
    static string managed;

    static void Main()
    {
        managed = @"D:\KSP\KSP_1.12.5_KGS\KSP_x64_Data\Managed";
        AppDomain.CurrentDomain.AssemblyResolve += ResolveDep;

        var asm = Assembly.LoadFrom(Path.Combine(managed, "Assembly-CSharp.dll"));
        var t = asm.GetType("PartLoader");
        var ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
        foreach (var mm in ms)
        {
            if (mm.Name == "CompilePartInfo")
            {
                Console.WriteLine("==== " + mm.Name + " ====");
                var body = mm.GetMethodBody();
                if (body == null) { Console.WriteLine("(no body)"); continue; }
                Decode(body.GetILAsByteArray(), mm.Module);
            }
        }
    }

    static readonly Dictionary<short, OpCode> ops = BuildOps();

    static Dictionary<short, OpCode> BuildOps()
    {
        var d = new Dictionary<short, OpCode>();
        foreach (var f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            var op = (OpCode)f.GetValue(null);
            d[op.Value] = op;
        }
        return d;
    }

    static void Decode(byte[] il, Module mod)
    {
        int i = 0;
        while (i < il.Length)
        {
            int offset = i;
            short code = il[i++];
            if (code == 0xFE)
                code = (short)(0xFE00 | il[i++]);

            OpCode op;
            if (!ops.TryGetValue(code, out op))
            {
                Console.WriteLine(offset + ": ??? " + code.ToString("x"));
                continue;
            }

            string extra = "";
            int size = 0;
            switch (op.OperandType)
            {
                case OperandType.InlineNone: break;
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                case OperandType.ShortInlineBrTarget: size = 1; break;
                case OperandType.InlineVar: size = 2; break;
                case OperandType.InlineI:
                case OperandType.InlineBrTarget:
                case OperandType.ShortInlineR: size = 4; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: size = 8; break;
                case OperandType.InlineSwitch:
                    int n = BitConverter.ToInt32(il, i);
                    size = 4 + 4 * n;
                    extra = "switch(" + n + ")";
                    break;
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineType:
                case OperandType.InlineTok:
                case OperandType.InlineString:
                case OperandType.InlineSig:
                    size = 4;
                    int token = BitConverter.ToInt32(il, i);
                    try
                    {
                        var member = mod.ResolveMember(token);
                        if (member != null)
                            extra = (member.DeclaringType != null
                                ? member.DeclaringType.Name + "." : "")
                                + member.Name;
                    }
                    catch { extra = "token:" + token.ToString("x8"); }
                    break;
            }
            Console.WriteLine(offset + ": " + op.Name
                + (extra.Length > 0 ? "  " + extra : ""));
            i += size;
        }
    }

    static Assembly ResolveDep(object sender, ResolveEventArgs args)
    {
        var name = new AssemblyName(args.Name).Name + ".dll";
        var path = Path.Combine(managed, name);
        if (File.Exists(path)) return Assembly.LoadFrom(path);
        var fw = Path.Combine(
            @"C:\Windows\Microsoft.NET\Framework64\v4.0.30319", name);
        if (File.Exists(fw)) return Assembly.LoadFrom(fw);
        return null;
    }
}
