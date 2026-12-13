using System;
using System.Collections.Generic;

namespace YggdraTrainer
{
    // Offline emitter only; no process or file access.
    internal static class CardReuseHookBuilder
    {
        internal const uint CardFlag = 0x2;
        internal const int StubOffset = 0x6000;

        internal static HookDefinition[] Build(long moduleBase, long allocationBase, long flagsAddress)
        {
            if (moduleBase <= 0 || allocationBase <= 0 || flagsAddress <= 0 || (flagsAddress & 3) != 0)
                throw new ArgumentException("Invalid card-hook addresses.");
            var code = new List<byte>();
            code.AddRange(new byte[] { 0x41, 0x53, 0x49, 0xBB }); // save R11; MOV R11, flags
            code.AddRange(BitConverter.GetBytes(flagsAddress));
            code.AddRange(new byte[] {
                0x41, 0xF6, 0x03, 0x02, // TEST byte[R11], card flag
                0x41, 0x5B,             // restore R11; flags remain valid
                0x74, 0x04,             // disabled -> native OR
                0x24, 0x7F,             // enabled: AND AL,7Fh
                0xEB, 0x02,             // -> shared store
                0x0C, 0x80,             // native OR AL,80h
                0x88, 0x41, 0x02,       // native MOV byte[RCX+2],AL
                0xFF, 0x25, 0, 0, 0, 0 // absolute indirect JMP; no register clobber
            });
            code.AddRange(BitConverter.GetBytes(checked(moduleBase + CardReusePlan.SiteRva + 5)));
            return new[] {
                new HookDefinition {
                    Name = "reusable-battle-cards", SiteRva = CardReusePlan.SiteRva,
                    OriginalBytes = new byte[] { 0x0C, 0x80, 0x88, 0x41, 0x02 },
                    StubOffset = StubOffset, StubBytes = code.ToArray()
                }
            };
        }
    }
}
