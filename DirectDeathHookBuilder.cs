using System;
using System.Collections.Generic;

namespace YggdraTrainer
{
    // Offline code emitter only. Does not inspect or modify any process/file.
    // Ownership classifier ABI at allocation+800h: RCX=squad; EAX=0 unknown,
    // 1 allied, 2 opposing. Other GP registers and RFLAGS are preserved.
    internal static class DirectDeathHookBuilder
    {
        private sealed class Asm
        {
            internal readonly List<byte> B = new List<byte>();
            private readonly Dictionary<string, int> labels = new Dictionary<string, int>();
            private readonly List<Tuple<int, string>> fixes = new List<Tuple<int, string>>();
            internal void E(params byte[] bytes) { B.AddRange(bytes); }
            internal void D(int value) { B.AddRange(BitConverter.GetBytes(value)); }
            internal void Q(long value) { B.AddRange(BitConverter.GetBytes(value)); }
            internal void Label(string name) { labels.Add(name, B.Count); }
            internal void J(byte condition, string label) { E(0x0F, condition); fixes.Add(Tuple.Create(B.Count, label)); D(0); }
            internal void Jump(string label) { E(0xE9); fixes.Add(Tuple.Create(B.Count, label)); D(0); }
            internal void AbsoluteJump(long address) { E(0xFF, 0x25, 0, 0, 0, 0); Q(address); }
            internal void Call(long address) { E(0x48, 0xB8); Q(address); E(0xFF, 0xD0); }
            internal byte[] Finish()
            {
                foreach (Tuple<int, string> fix in fixes) {
                    byte[] offset = BitConverter.GetBytes(checked(labels[fix.Item2] - fix.Item1 - 4));
                    for (int i = 0; i < 4; i++) B[fix.Item1 + i] = offset[i];
                }
                return B.ToArray();
            }
        }

        private sealed class Site
        {
            internal string Name;
            internal int File, SkipFile, GodSkipFile, Page, TargetKind, DeathType, QueueKind;
            internal bool MarkerConsumer;
            internal byte[] Original;
        }

        public static HookDefinition[] Build(long moduleBase, long allocationBase, long flagsAddress)
        {
            if (moduleBase <= 0 || allocationBase <= 0 || flagsAddress <= 0 || (flagsAddress & 3) != 0)
                throw new ArgumentException("Invalid module/allocation/flags address.");
            Site[] sites = {
                new Site {Name="direct-leader-critical",File=0x106E1,SkipFile=0x10715,GodSkipFile=0x10715,Page=1,TargetKind=0,DeathType=0,QueueKind=1,
                    Original=new byte[]{0x48,0x8B,0x8B,0x30,0x0A,0,0}},
                new Site {Name="direct-timed-leader-loss",File=0x2B173,SkipFile=0x2B1AB,GodSkipFile=0x2B1AB,Page=2,TargetKind=1,DeathType=3,QueueKind=2,
                    Original=new byte[]{0x66,0x89,0x77,0x0C,0x0F,0xB7,0x47,0x0E}},
                new Site {Name="direct-skill-leader-loss",File=0x3EB9A,SkipFile=0x3EBD9,GodSkipFile=0x3EBD9,Page=3,TargetKind=2,DeathType=3,QueueKind=2,
                    Original=new byte[]{0x48,0x8B,0x87,0x30,0x0A,0,0}},
                new Site {Name="skill-member-loss-preparation",File=0x3F050,SkipFile=0x3F105,GodSkipFile=0x3F16C,Page=4,TargetKind=2,DeathType=3,QueueKind=0,
                    Original=new byte[]{0x4C,0x8B,0x87,0x30,0x0A,0,0}},
                new Site {Name="skill-inline-member-loss",File=0x3F360,SkipFile=0x3F3CA,GodSkipFile=0x3F3CA,Page=5,TargetKind=3,DeathType=3,QueueKind=0,MarkerConsumer=true,
                    Original=new byte[]{0x49,0x0F,0xBE,0xC3,0x4C,0x8B,0xC1}},
                new Site {Name="skill-deferred-member-loss",File=0x3FC26,SkipFile=0x3FC6F,GodSkipFile=0x3FC6F,Page=6,TargetKind=2,DeathType=3,QueueKind=0,MarkerConsumer=true,
                    Original=new byte[]{0x48,0x8B,0x8F,0x30,0x0A,0,0}}
            };
            List<HookDefinition> result = new List<HookDefinition>();
            foreach (Site site in sites) {
                byte[] stub = BuildSite(site, moduleBase, allocationBase, flagsAddress);
                if (stub.Length > 0x1000) throw new InvalidOperationException("Direct-death stub exceeds its page.");
                result.Add(new HookDefinition {
                    Name=site.Name, SiteRva=site.File+0xC00, OriginalBytes=site.Original,
                    StubOffset=site.Page*0x1000, StubBytes=stub
                });
            }
            return result.ToArray();
        }

        private static byte[] BuildSite(Site site, long moduleBase, long allocationBase, long flagsAddress)
        {
            Asm a = new Asm();
            Save(a);
            a.E(0x48,0xB8); a.Q(flagsAddress);
            a.E(0xF6,0x00,0x01); a.J(0x84,"native");

            // Original context registers are still unchanged after Save.
            if (site.TargetKind==0) a.E(0x48,0x8B,0x83,0x30,0x0A,0,0); // [RBX+A30]
            else if (site.TargetKind==1) a.E(0x48,0x89,0xF8);          // RDI
            else if (site.TargetKind==2) a.E(0x48,0x8B,0x87,0x30,0x0A,0,0); // [RDI+A30]
            else a.E(0x48,0x89,0xC8);                                // RCX
            a.E(0x48,0x89,0x44,0x24,0x20,0x48,0x89,0xC1); // local target; RCX=target
            a.Call(checked(allocationBase+0x800));
            a.E(0x83,0xF8,0x01); a.J(0x84,"allied");
            a.Jump("native"); // direct/skill/intro enemy damage remains native

            a.Label("allied");
            a.E(0x48,0xB8); a.Q(flagsAddress);
            a.E(0xF6,0x00,0x01); a.J(0x84,"native");
            if (site.MarkerConsumer) {
                // These entry points precede or border native marker tests.
                // Never skip a normal positive, zero or unrelated-negative slot.
                if(site.TargetKind==3)a.E(0x41,0x0F,0xB6,0xD3); // original R11B index
                else a.E(0x89,0xF2); // original ESI index
                a.E(0x83,0xFA,0x01);a.J(0x82,"native");
                a.E(0x83,0xFA,0x08);a.J(0x83,"native");
                a.E(0x48,0x8B,0x44,0x24,0x20,0x0F,0xB6,0x48,0x2B,0xC1,0xE9,0x04);
                a.E(0x39,0xCA);a.J(0x83,"native");
                a.E(0x66,0x83,0x7C,0x50,0x0E,0xFF);a.J(0x85,"native");
                RestoreKnownMarkers(a);
            }
            if (site.QueueKind==0) {
                a.E(0x48,0x8B,0x44,0x24,0x20,0x66,0xC7,0x40,0x0C,0,0); // cancel remaining skill damage budget
            }
            Restore(a);
            // Preparation's native failure path clears effect success(+28),
            // using original R10=effect and R15B=0; it advances state normally.
            a.AbsoluteJump(checked(moduleBase+site.GodSkipFile+0xC00));

            a.Label("native");
            Restore(a);
            a.E(site.Original);
            a.AbsoluteJump(checked(moduleBase+site.File+0xC00+site.Original.Length));
            return a.Finish();
        }

        private static void RestoreKnownMarkers(Asm a)
        {
            // At these two exact consumers, -1 means selected-for-removal, not
            // already dead. Live nonleader slots are always baseHP(+2); native
            // init/rescaler/revival paths confirm it. Never revive zero slots.
            a.E(0x48,0x8B,0x44,0x24,0x20); // RAX target
            a.E(0x0F,0xBF,0x50,0x02,0x85,0xD2); a.J(0x8E,"native");
            a.E(0x66,0x3B,0x50,0x06); a.J(0x8F,"native");
            a.E(0x44,0x0F,0xB6,0x40,0x2B,0x41,0xC1,0xE8,0x04); // total members
            a.E(0xB9,0x01,0,0,0);
            a.Label("markers");
            a.E(0x44,0x39,0xC1); a.J(0x83,"markersDone");
            a.E(0x66,0x83,0x7C,0x48,0x0E,0xFF); a.J(0x85,"nextMarker");
            a.E(0x66,0x89,0x54,0x48,0x0E); // replace only signed-1 with positive baseHP
            a.Label("nextMarker"); a.E(0xFF,0xC1); a.Jump("markers");
            a.Label("markersDone");
        }

        private static void Save(Asm a)
        {
            // All six sites have RSP%16==0 in their native function bodies.
            // 16 pushes (flags+15 GP regs) and A0h local bytes preserve that
            // alignment. [RSP..1F] is Win64 shadow space for every call.
            a.E(0x9C,0x50,0x51,0x52,0x53,0x55,0x56,0x57,
                0x41,0x50,0x41,0x51,0x41,0x52,0x41,0x53,
                0x41,0x54,0x41,0x55,0x41,0x56,0x41,0x57);
            a.E(0x48,0x81,0xEC,0xA0,0,0,0);
            // Preserve volatile SIMD registers as the new native call may use
            // them. XMM6..15 are nonvolatile under the native Win64 ABI.
            for (int register=0;register<6;register++) Xmm(a,false,register,0x40+16*register);
        }

        private static void Restore(Asm a)
        {
            for (int register=0;register<6;register++) Xmm(a,true,register,0x40+16*register);
            a.E(0x48,0x81,0xC4,0xA0,0,0,0,
                0x41,0x5F,0x41,0x5E,0x41,0x5D,0x41,0x5C,
                0x41,0x5B,0x41,0x5A,0x41,0x59,0x41,0x58,
                0x5F,0x5E,0x5D,0x5B,0x5A,0x59,0x58,0x9D);
        }

        private static void Xmm(Asm a,bool load,int register,int offset)
        {
            a.E(0xF3,0x0F,(byte)(load?0x6F:0x7F)); // MOVDQU
            if (offset<=0x7F) a.E((byte)(0x44|(register<<3)),0x24,(byte)offset);
            else { a.E((byte)(0x84|(register<<3)),0x24); a.D(offset); }
        }
    }
}
