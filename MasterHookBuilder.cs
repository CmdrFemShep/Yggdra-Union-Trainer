using System.Collections.Generic;
namespace YggdraTrainer
{
    internal static class MasterHookBuilder
    {
        internal const int FlagsOffset=0x20000;
        internal const int ReplayControlOffset=0x20100;
        internal const int ScriptOffset=0x30000;
        internal static HookDefinition[] Build(long moduleBase,long allocationBase,long flagsAddress)
        {
            var hooks=new List<HookDefinition>();
            hooks.AddRange(DamageHookBuilder.Build(moduleBase,allocationBase,flagsAddress));
            foreach(HookDefinition h in MoraleHookBuilder.Build(moduleBase,allocationBase+0x8000,flagsAddress+4)) { h.StubOffset+=0x8000;hooks.Add(h); }
            foreach(HookDefinition h in CardReuseHookBuilder.Build(moduleBase,allocationBase+0x8000,flagsAddress+8)) { h.StubOffset+=0x8000;hooks.Add(h); }
            HookDefinition replay=OasisReplayHookBuilder.Build(moduleBase,allocationBase+0x10000,
                allocationBase+ReplayControlOffset,allocationBase+ScriptOffset,allocationBase+ScriptOffset+OasisReplayScript.BridgeOffset);
            replay.StubOffset+=0x10000;hooks.Add(replay);
            return hooks.ToArray();
        }
    }
}
