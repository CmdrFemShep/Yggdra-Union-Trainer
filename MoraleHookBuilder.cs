using System;
using System.Collections.Generic;

namespace YggdraTrainer
{
// Emits bytes only: no process access, native game calls or file I/O.
internal static class MoraleHookBuilder
{
    private sealed class Asm
    {
        internal readonly List<byte> B = new List<byte>();
        readonly Dictionary<string,int> labels = new Dictionary<string,int>();
        readonly List<Tuple<int,string>> fixes = new List<Tuple<int,string>>();
        internal void E(params byte[] b) { B.AddRange(b); }
        internal void Q(long n) { B.AddRange(BitConverter.GetBytes(n)); }
        internal void Label(string n) { labels.Add(n,B.Count); }
        internal void J(byte cc,string n) { E(0x0F,cc);fixes.Add(Tuple.Create(B.Count,n));E(0,0,0,0); }
        internal void Abs(long target) { E(0xFF,0x25,0,0,0,0);Q(target); }
        internal byte[] Finish() {
            foreach(var f in fixes) {
                byte[] d=BitConverter.GetBytes(checked(labels[f.Item2]-f.Item1-4));
                for(int i=0;i<4;i++)B[f.Item1+i]=d[i];
            }
            return B.ToArray();
        }
    }

    // RCX is the proposed persistent unit. RDX is preserved even during DIV.
    // All rejection paths lead to "done" without any write. This intentionally
    // does not classify ailment/status7 or map+116 as a dead/invalid unit.
    private static void AlliedGuard(Asm a,long moduleBase,long flagsAddress)
    {
        a.E(0x48,0xB8);a.Q(flagsAddress);
        a.E(0xF6,0x00,0x01);a.J(0x84,"done");
        a.E(0x49,0xB8);a.Q(checked(moduleBase+0x323C60));
        a.E(0x48,0x89,0xC8,0x4C,0x29,0xC0); // RAX = unit-array base
        a.E(0x48,0x3D,0xA0,0x09,0,0);a.J(0x83,"done");
        a.E(0x52,0x31,0xD2,0x41,0xB8,0x38,0,0,0,0x49,0xF7,0xF0);
        a.E(0x49,0x89,0xD1,0x5A,0x4D,0x85,0xC9);a.J(0x85,"done");
        a.E(0x49,0x89,0xC1); // R9 = unit index
        a.E(0xF6,0x01,0x01);a.J(0x84,"done");
        a.E(0x0F,0xB7,0x41,0x12,0x85,0xC0);a.J(0x84,"done");
        a.E(0x66,0x3B,0x41,0x14);a.J(0x87,"done"); // current <= max
        a.E(0x44,0x0F,0xB6,0x41,0x04,0x41,0x83,0xF8,0x2A);a.J(0x83,"done");
        a.E(0x4D,0x69,0xD0,0x24,0x01,0,0,0x48,0xB8);a.Q(checked(moduleBase+0x32A260));
        a.E(0x49,0x01,0xC2); // R10 = map record
        a.E(0x66,0x45,0x39,0x4A,0x02);a.J(0x85,"done");
        a.E(0x45,0x38,0x42,0x04);a.J(0x85,"done");
        a.E(0x41,0xF6,0x82,0x0C,0x01,0,0,0x01);a.J(0x84,"done");
        a.E(0x41,0xF6,0x82,0x0C,0x01,0,0,0xC0);a.J(0x85,"done");
        a.E(0x41,0x0F,0xB6,0x82,0x17,0x01,0,0,0x83,0xF8,0x04);a.J(0x87,"done");
        a.E(0xA8,0xFB);a.J(0x85,"done"); // exactly faction0 or4
    }

    public static HookDefinition[] Build(long moduleBase,long allocationBase,long flagsAddress)
    {
        if(moduleBase<=0 || allocationBase<=0 || flagsAddress<=0 || (flagsAddress&3)!=0)
            throw new ArgumentException("Invalid module/allocation/flags address");
        var hooks=new List<HookDefinition>();
        for(int kind=0;kind<2;kind++) {
            var a=new Asm();
            // Preserve RFLAGS and all scratch registers. No CALL instructions.
            a.E(0x9C,0x50,0x41,0x50,0x41,0x51,0x41,0x52);
            AlliedGuard(a,moduleBase,flagsAddress);
            if(kind==0) a.E(0x66,0x31,0xD2); // subtraction: damage becomes zero
            else {
                a.E(0x66,0x3B,0x51,0x12);a.J(0x83,"done");
                a.E(0x66,0x8B,0x51,0x12); // setter: preserve old morale on lowering
            }
            a.Label("done");a.E(0x41,0x5A,0x41,0x59,0x41,0x58,0x58,0x9D);
            byte[] original=kind==0 ? new byte[]{0x44,0x0F,0xB7,0x41,0x12,0x0F,0xB7,0xC2}
                                  : new byte[]{0x0F,0xB7,0x41,0x14,0x66,0x89,0x51,0x12};
            int site=kind==0 ? 0xD140 : 0xD100;
            a.E(original);a.Abs(checked(moduleBase+site+original.Length));
            byte[] stub=a.Finish();
            if(stub.Length>4096)throw new InvalidOperationException("Morale stub exceeds page");
            hooks.Add(new HookDefinition { Name=kind==0?"allied-morale-subtract":"allied-morale-set",
                SiteRva=site,OriginalBytes=original,StubOffset=kind*0x1000,StubBytes=stub });
        }
        {
            var a=new Asm();
            a.E(0x9C,0x50,0x51,0x41,0x50,0x41,0x51,0x41,0x52);
            a.E(0x4C,0x89,0xD9); // RCX = original R11 target
            AlliedGuard(a,moduleBase,flagsAddress);
            a.E(0x0F,0xB7,0x41,0x12,0x66,0x39,0x44,0x24,0x20);a.J(0x83,"done");
            a.E(0x66,0x89,0x44,0x24,0x20); // only saved AX is replaced
            a.Label("done");a.E(0x41,0x5A,0x41,0x59,0x41,0x58,0x59,0x58,0x9D);
            byte[] original={0x66,0x41,0x89,0x43,0x12};a.E(original);
            a.Abs(checked(moduleBase+0xD45CE));
            hooks.Add(new HookDefinition { Name="allied-script-morale-set", SiteRva=0xD45C9,
                OriginalBytes=original,StubOffset=0x2000,StubBytes=a.Finish() });
        }
        {
            var a=new Asm();
            a.E(0x9C,0x50,0x51,0x41,0x50,0x41,0x51,0x41,0x52);
            a.E(0x48,0xB8);a.Q(checked(moduleBase+0x3B7260));
            a.E(0x48,0x39,0xC1);a.J(0x85,"done");
            a.E(0x80,0xB9,0x60,0x0A,0,0,0x0A);a.J(0x85,"done");
            a.E(0x48,0x8B,0x89,0x50,0x09,0,0); // target persistent unit
            AlliedGuard(a,moduleBase,flagsAddress);
            a.E(0x4C,0x8B,0x54,0x24,0x18,0x0F,0xB7,0x41,0x12);
            a.E(0x66,0x41,0x39,0x82,0x14,0x09,0,0);a.J(0x83,"done");
            a.E(0x66,0x41,0x89,0x82,0x14,0x09,0,0); // keep post-duel proposal coherent
            a.Label("done");a.E(0x41,0x5A,0x41,0x59,0x41,0x58,0x59,0x58,0x9D);
            byte[] original={0x0F,0xB7,0x81,0x14,0x09,0,0};a.E(original);
            a.Abs(checked(moduleBase+0x177B9));
            hooks.Add(new HookDefinition { Name="allied-special-duel-morale", SiteRva=0x177B2,
                OriginalBytes=original,StubOffset=0x3000,StubBytes=a.Finish() });
        }
        return hooks.ToArray();
    }
}
}
