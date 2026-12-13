using System;
using System.Collections.Generic;

namespace YggdraTrainer
{
    // Pure offline emitter. No process access or writes. The host installs this
    // only after validating the exact executable and private replay payload.
    internal static class OasisReplayHookBuilder
    {
        internal const int SiteRva = 0xC88E;
        internal const int ControlBytes = 0x260;
        internal const int SavedVmOffset = 0x40;
        internal const int VmBytes = 0x1E0;
        internal const int ParentAfterBridge = 15;
        internal static int EventTableOffset(int stage)
        {
            switch(stage) {
                case 152:return 0x4;
                case 153:return 0x4388;
                case 154:case 155:return 0x62F0;
                case 156:case 157:return 0xA4A0;
                default:return -1;
            }
        }

        // Control protocol: +0 status (0 idle,1 requested,2 playing,3 restored;
        // 100..106 rejected,200 unexpected completion context). +8 saved main flags;
        // +C actors49/4A; +E main2A; +F main2F; +10 movement166; +11 phase167;
        // +12 fieldsubstate; +14 previousmode; +18 starting stage (u16);
        // +28 original script pointer;
        // +30 map pointer; +38 unit pointer; +40..21F original VM bytes.
        // +220..247 contain the original hidden bit8 for map slots0..39.
        // No caller-supplied pointers are read from the control page.
        public static HookDefinition Build(long moduleBase, long allocationBase,
            long controlAddress, long privateScriptAddress, long bridgeAddress)
        {
            if (moduleBase <= 0 || allocationBase <= 0 || controlAddress <= 0 ||
                privateScriptAddress <= 0 || bridgeAddress <= privateScriptAddress ||
                (controlAddress & 7) != 0)
                throw new ArgumentException("Invalid replay addresses.");
            Asm a = new Asm();
            Save(a);
            a.Mov(12, moduleBase); a.Mov(13, controlAddress);
            a.CmpM(13,0,1,4); a.J(0x84,"request");
            a.CmpM(13,0,2,4); a.J(0x84,"completeCheck");
            a.Jump("native");

            a.Label("request");
            a.CmpM(12,0x324C64,15,4); a.J(0x85,"reject100");
            a.CmpM(12,0x33E100,4,1); a.J(0x85,"reject100");
            LoadFixedState(a,"reject102");
            a.Load(0,14,0x15E,2);a.CmpI(0,152);a.J(0x82,"reject101");
            a.CmpI(0,157);a.J(0x87,"reject101");
            // Native BC sets gallery bit61 even on a display-only replay.
            // Require it already set, so this request cannot create an unlock.
            a.Load(0,12,0x2E7A40,8);a.Lea(1,12,0x3B2400);
            a.Cmp(0,1,8);a.J(0x85,"reject106");
            a.TestM8(0,0x3A,0x20);a.J(0x84,"reject106");
            a.CmpM(14,0x167,0,1); a.J(0x85,"reject105");
            a.CmpM(14,0x49,0xFFFF,2); a.J(0x85,"reject103");
            a.CmpM(14,0x2A,0,1); a.J(0x85,"reject103");
            IdleVm(a,"reject102");
            a.Load(0,12,0x324F48,8); a.Test(0,0,8); a.J(0x84,"reject102");
            a.Load(1,15,0x30,8); a.Cmp(0,1,8); a.J(0x85,"reject102");
            a.Load(1,14,0x15E,2);
            for(int stage=152;stage<=157;stage++) {a.CmpI(1,stage);a.J(0x84,"table"+stage);}
            a.Jump("reject101");
            for(int stage=152;stage<=157;stage++) {
                a.Label("table"+stage);a.Lea(2,0,EventTableOffset(stage));a.Jump("checkTable");
            }
            a.Label("checkTable");a.Load(1,15,0x28,8);a.Cmp(1,2,8);a.J(0x85,"reject102");

            // Yggdra is persistent unit1. Its current map identity must agree
            // in both directions; no guessed slot or inactive reserve record.
            a.Lea(6,12,0x323C60+56);
            a.TestM8(6,0,1); a.J(0x84,"reject104");
            a.CmpM(6,0x0A,7,1); a.J(0x84,"reject104");
            a.Load(0,6,0x12,2); a.Test(0,0,4); a.J(0x84,"reject104");
            a.Load(1,6,0x14,2); a.Cmp(0,1,4); a.J(0x87,"reject104");
            a.Load(7,6,4,1); a.CmpI(7,42); a.J(0x83,"reject104");
            a.E(0x48,0x69,0xDF); a.D(0x124); // imul rbx,rdi,124h
            a.E(0x4C,0x01,0xE3); a.AddI(3,0x32A260);
            a.CmpM(3,2,1,2); a.J(0x85,"reject104");
            a.Load(0,3,4,1); a.Cmp(0,7,4); a.J(0x85,"reject104");
            a.TestM8(3,0x10C,1); a.J(0x84,"reject104");
            a.TestM8(3,0x10C,0xC0); a.J(0x85,"reject104");
            a.CmpM(3,0x117,0,1); a.J(0x85,"reject104");

            CopyField(a,14,0,13,8,4);
            CopyField(a,14,0x49,13,0xC,2);
            CopyField(a,14,0x2A,13,0xE,1);
            CopyField(a,14,0x2F,13,0xF,1);
            CopyField(a,14,0x166,13,0x10,1);
            CopyField(a,14,0x167,13,0x11,1);
            CopyField(a,12,0x33E100,13,0x12,1);
            CopyField(a,12,0x323C0C,13,0x14,4);
            CopyField(a,14,0x15E,13,0x18,2);
            CopyField(a,12,0x324F48,13,0x28,8);
            a.Store(13,0x30,3,8); a.Store(13,0x38,6,8);
            a.Lea(7,13,SavedVmOffset); a.E(0x4C,0x89,0xFE); // rsi=vm
            a.E(0xB9);a.D(VmBytes/8);a.E(0xFC,0xF3,0x48,0xA5);
            // Native opcode98 temporarily hides/shows forty map slots and
            // otherwise loses an already-hidden bit. Preserve only that bit.
            a.Lea(7,12,0x32A260);a.Lea(6,13,0x220);a.E(0xB9);a.D(40);
            a.Label("saveHidden");a.Load(0,7,0x10D,1);a.E(0x24,0x01);a.Store(6,0,0,1);
            a.AddI(7,0x124);a.E(0x48,0xFF,0xC6,0xFF,0xC9);a.J(0x85,"saveHidden");

            a.E(0xB9);a.D(2);a.Call(moduleBase+0xC7370);
            a.StoreI(14,0x49,1,1);
            a.Load(0,13,0x30,8);a.Load(0,0,4,1);a.Store(14,0x4A,0,1);

            // Private parent omits generic tactical/item cleanup. Scene payload
            // builder places its proven visual cleanup+STOP after the bridge.
            a.Mov(0,privateScriptAddress);a.Store(15,0x30,0,8);
            a.Mov(0,bridgeAddress+ParentAfterBridge);a.Store(15,0x38,0,8);
            a.StoreI(15,0x40,0,4);a.StoreI(15,0x44,0,4);
            a.Mov(0,privateScriptAddress);a.Store(15,0x48,0,8);
            a.Mov(0,bridgeAddress);a.Store(15,0x50,0,8);
            a.StoreI(15,0x58,0,4);a.StoreI(15,0x5C,0,4);
            a.StoreI(15,0x1B0,1,4);a.Lea(0,15,0x48);a.Store(15,0x1B8,0,8);
            a.StoreI(12,0x33E100,0xD,1);
            a.E(0x31,0xC9);a.Call(moduleBase+0x103B40); // native hide selection visuals
            a.StoreI(12,0x323C0C,15,4);a.StoreI(12,0x324C64,7,4);
            a.StoreI(13,0,2,4);a.Jump("native");

            a.Label("completeCheck");
            a.CmpM(12,0x324C64,15,4);a.J(0x85,"native");
            LoadFixedState(a,"native");IdleVm(a,"native");
            a.Load(0,12,0x324F48,8);a.Load(1,13,0x28,8);a.Cmp(0,1,8);a.J(0x85,"reject200");
            a.Load(0,14,0x15E,2);a.Load(1,13,0x18,2);a.Cmp(0,1,4);a.J(0x85,"reject200");
            a.CmpM(14,0x2A,0,1);a.J(0x85,"reject200");
            // First returning map tick, BEFORE native substate D can consume
            // a movement/action. Restore saved VM and caller context atomically
            // with respect to the game's own single-thread dispatch.
            a.E(0x4C,0x89,0xFF);a.Lea(6,13,SavedVmOffset); // rdi=vm
            a.E(0xB9);a.D(VmBytes/8);a.E(0xFC,0xF3,0x48,0xA5);
            // The visual parent clears flag3, and the scene toggles flag29;
            // preserve these and the initializer's event flags25..28.
            a.Load(0,13,8,4);a.E(0x25);a.D(0x3E000008);
            a.Load(1,14,0,4);a.E(0x81,0xE1);a.D(unchecked((int)0xC1FFFFF7));
            a.E(0x09,0xC8);a.Store(14,0,0,4);
            CopyField(a,13,0xC,14,0x49,2);CopyField(a,13,0xE,14,0x2A,1);
            CopyField(a,13,0xF,14,0x2F,1);CopyField(a,13,0x10,14,0x166,1);
            CopyField(a,13,0x11,14,0x167,1);CopyField(a,13,0x12,12,0x33E100,1);
            CopyField(a,13,0x14,12,0x323C0C,4);
            a.Lea(7,12,0x32A260);a.Lea(6,13,0x220);a.E(0xB9);a.D(40);
            a.Label("restoreHidden");a.Load(0,7,0x10D,1);a.E(0x24,0xFE,0x0A,0x06);a.Store(7,0x10D,0,1);
            a.AddI(7,0x124);a.E(0x48,0xFF,0xC6,0xFF,0xC9);a.J(0x85,"restoreHidden");
            a.StoreI(13,0,3,4);a.Jump("native");

            foreach(int n in new int[]{100,101,102,103,104,105,106,200}) {
                a.Label("reject"+n);a.StoreI(13,0,n,4);a.Jump("native");
            }
            a.Label("native");Restore(a);
            // Original RIP-relative instruction, relocated without modifying
            // any flags or any register other than its intended RAX output.
            a.E(0x48,0xB8);a.Q(moduleBase+0x324C64);a.E(0x48,0x63,0x00);
            a.Abs(moduleBase+SiteRva+7);
            byte[] bytes=a.Finish();
            if(bytes.Length>0xF000)throw new InvalidOperationException("Replay stub exceeds code region.");
            return new HookDefinition {Name="oasis-replay-main-dispatch",SiteRva=SiteRva,
                OriginalBytes=new byte[]{0x48,0x63,0x05,0xCF,0x83,0x31,0},StubOffset=0,StubBytes=bytes};
        }

        static void LoadFixedState(Asm a,string fail) {
            a.Load(14,12,0x2E53B8,8);a.Lea(0,12,0x325460);a.Cmp(14,0,8);a.J(0x85,fail);
            a.Load(15,12,0x31B388,8);a.Lea(0,12,0x324F50);a.Cmp(15,0,8);a.J(0x85,fail);
        }
        static void IdleVm(Asm a,string fail) {
            a.CmpM(15,0x1B0,0,4);a.J(0x85,fail);
            a.Load(0,15,0x1B8,8);a.Lea(1,15,0x30);a.Cmp(0,1,8);a.J(0x85,fail);
            a.CmpM(15,0x1DC,unchecked((int)0x80000001),4);a.J(0x85,fail);
        }
        static void CopyField(Asm a,int src,int so,int dest,int d,int width) {a.Load(0,src,so,width);a.Store(dest,d,0,width);}
        static void Save(Asm a) {
            // Native body RSP is 16-byte aligned; 16 pushes plus A0h preserve
            // it and reserve Win64 shadow space for both native calls.
            a.E(0x9C,0x50,0x51,0x52,0x53,0x55,0x56,0x57,0x41,0x50,0x41,0x51,0x41,0x52,0x41,0x53,0x41,0x54,0x41,0x55,0x41,0x56,0x41,0x57);
            a.E(0x48,0x81,0xEC,0xA0,0,0,0);for(int r=0;r<6;r++)a.Xmm(false,r,0x40+16*r);
        }
        static void Restore(Asm a) {
            for(int r=0;r<6;r++)a.Xmm(true,r,0x40+16*r);
            a.E(0x48,0x81,0xC4,0xA0,0,0,0,0x41,0x5F,0x41,0x5E,0x41,0x5D,0x41,0x5C,0x41,0x5B,0x41,0x5A,0x41,0x59,0x41,0x58,0x5F,0x5E,0x5D,0x5B,0x5A,0x59,0x58,0x9D);
        }
        sealed class Asm {
            readonly List<byte> b=new List<byte>();readonly Dictionary<string,int> labels=new Dictionary<string,int>();readonly List<Tuple<int,string>> fixes=new List<Tuple<int,string>>();
            internal void E(params byte[] x){b.AddRange(x);}internal void D(int x){b.AddRange(BitConverter.GetBytes(x));}internal void Q(long x){b.AddRange(BitConverter.GetBytes(x));}
            internal void Label(string n){labels.Add(n,b.Count);}internal void J(byte c,string n){E(0x0F,c);fixes.Add(Tuple.Create(b.Count,n));D(0);}internal void Jump(string n){E(0xE9);fixes.Add(Tuple.Create(b.Count,n));D(0);}
            internal void Mov(int r,long v){E((byte)(r>=8?0x49:0x48),(byte)(0xB8+(r&7)));Q(v);}internal void Call(long v){Mov(0,v);E(0xFF,0xD0);}internal void Abs(long v){E(0xFF,0x25,0,0,0,0);Q(v);}
            void Rex(bool w,int r,int bas){int x=0x40|(w?8:0)|(r>=8?4:0)|(bas>=8?1:0);if(x!=0x40)E((byte)x);}
            void M(int r,int bas,int d){E((byte)(0x80|((r&7)<<3)|(bas&7)));if((bas&7)==4)E(0x24);D(d);}
            internal void Lea(int r,int bas,int d){Rex(true,r,bas);E(0x8D);M(r,bas,d);}
            internal void Load(int r,int bas,int d,int w){Rex(w==8,r,bas);if(w==1)E(0x0F,0xB6);else if(w==2)E(0x0F,0xB7);else E(0x8B);M(r,bas,d);}
            internal void Store(int bas,int d,int r,int w){if(w==2)E(0x66);Rex(w==8,r,bas);E((byte)(w==1?0x88:0x89));M(r,bas,d);}
            internal void StoreI(int bas,int d,int v,int w){if(w==2)E(0x66);Rex(w==8,0,bas);E((byte)(w==1?0xC6:0xC7));M(0,bas,d);if(w==1)E((byte)v);else if(w==2)E((byte)v,(byte)(v>>8));else D(v);}
            internal void CmpM(int bas,int d,int v,int w){if(w==2)E(0x66);Rex(w==8,0,bas);E((byte)(w==1?0x80:0x81));M(7,bas,d);if(w==1)E((byte)v);else if(w==2)E((byte)v,(byte)(v>>8));else D(v);}
            internal void TestM8(int bas,int d,byte v){Rex(false,0,bas);E(0xF6);M(0,bas,d);E(v);}
            internal void Cmp(int lhs,int rhs,int w){Rex(w==8,rhs,lhs);E(0x39,(byte)(0xC0|((rhs&7)<<3)|(lhs&7)));}
            internal void Test(int lhs,int rhs,int w){Rex(w==8,rhs,lhs);E(0x85,(byte)(0xC0|((rhs&7)<<3)|(lhs&7)));}
            internal void CmpI(int r,int v){Rex(false,0,r);E(0x81,(byte)(0xF8|(r&7)));D(v);}
            internal void AddI(int r,int v){Rex(true,0,r);E(0x81,(byte)(0xC0|(r&7)));D(v);}
            internal void Xmm(bool load,int r,int d){E(0xF3,0x0F,(byte)(load?0x6F:0x7F));if(d<=0x7F)E((byte)(0x44|(r<<3)),0x24,(byte)d);else{E((byte)(0x84|(r<<3)),0x24);D(d);}}
            internal byte[] Finish(){foreach(var f in fixes){byte[] x=BitConverter.GetBytes(labels[f.Item2]-f.Item1-4);for(int i=0;i<4;i++)b[f.Item1+i]=x[i];}return b.ToArray();}
        }
    }
}
