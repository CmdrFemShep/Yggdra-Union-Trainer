using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace YggdraTrainer
{
    internal sealed class HookDefinition
    {
        public string Name;
        public int SiteRva;
        public byte[] OriginalBytes;
        public int StubOffset;
        public byte[] StubBytes;
    }

    internal sealed class TrainerEngine : IDisposable
    {
        private const uint ReadAccess = 0x0400 | 0x0010;
        private const uint WriteAccess = ReadAccess | 0x0020 | 0x0008;
        private const int AllocationSize = 0x80000;
        private const int FlagsOffset = 0x20000;
        private static readonly string[] SupportedHashes = {
            "16d5191f51f14fac0a860b27125efc31c0a9ac5b528034cad6d2b62cafdab817",
            "6076e853804f07532581221ae8e1f40fde3c8d32a44feeaf7dc2ee15b9867b93"
        };
        private Process process;
        private IntPtr handle;
        private long moduleBase;
        private int moduleSize;
        private long allocation;
        private HookDefinition[] hooks;
        private bool installed;
        private bool recoveryRequired;
        private uint options;
        private string status = "Start Yggdra Union, then click Attach. All options start OFF.";
        public uint Options { get { return IsAttached ? options : 0; } }
        public uint ReplayStatus { get { return IsAttached && installed ? BitConverter.ToUInt32(ReadExact(handle,allocation+MasterHookBuilder.ReplayControlOffset,4),0) : 0; } }
        internal static byte[] EncodeOptions(uint value)
        {
            byte[] flags=new byte[12];
            Buffer.BlockCopy(BitConverter.GetBytes(value&3),0,flags,0,4);
            Buffer.BlockCopy(BitConverter.GetBytes((value&4)!=0?1u:0u),0,flags,4,4);
            Buffer.BlockCopy(BitConverter.GetBytes((value&8)!=0?2u:0u),0,flags,8,4);
            return flags;
        }

        public bool IsAttached
        {
            get { try { return process != null && handle != IntPtr.Zero && !process.HasExited; } catch { return false; } }
        }
        public string StatusText
        {
            get { return process != null && !IsAttached ? "The game has closed. Attach again after restarting it." : status; }
        }

        public void Attach()
        {
            if (IsAttached) { status = "Already attached. Change the switches to enable or disable cheats."; return; }
            ReleaseExitedSession();
            Process[] matches = Process.GetProcessesByName("YggdraUnion");
            if (matches.Length != 1)
            {
                foreach (Process match in matches) match.Dispose();
                throw new InvalidOperationException(matches.Length == 0 ? "Yggdra Union is not running. Start it yourself, then click Attach." : "More than one Yggdra Union process is running. Leave only the intended game open.");
            }
            Process candidate = matches[0];
            IntPtr opened = IntPtr.Zero;
            try
            {
                ProcessModule module = candidate.MainModule;
                string hash;
                using (FileStream stream = new FileStream(module.FileName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (SHA256 sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                if (!SupportedHashes.Contains(hash))
                    throw new InvalidOperationException("This executable build is not supported. The trainer supports the inspected Steam build and its Oasis artwork patch.");
                opened = Native.OpenProcess(ReadAccess, false, candidate.Id);
                if (opened == IntPtr.Zero) throw AccessError("Cannot read the game process");
                long origin = module.BaseAddress.ToInt64();
                int length = module.ModuleMemorySize;
                if (length < 0x446000 || length > 0x800000) throw new InvalidOperationException("Unexpected game memory layout.");
                HookDefinition[] definitions = MasterHookBuilder.Build(origin, origin + 0x10000000, origin + 0x10020000);
                ValidatePlan(definitions, length);
                foreach (HookDefinition hook in definitions)
                {
                    ValidateDefinition(hook, length);
                    RequireBytes(opened, origin + hook.SiteRva, hook.OriginalBytes, "Another trainer or mod is active. Detach the older trainers, then try Attach again.");
                }
                VerifyCodeGuards(opened, origin, definitions, 0);
                process = candidate; handle = opened; moduleBase = origin; moduleSize = length;
                candidate = null; opened = IntPtr.Zero; options = 0;
                status = "Attached to Yggdra Union (PID " + process.Id + "). All options are OFF. No game memory has been changed.";
            }
            finally
            {
                if (opened != IntPtr.Zero) Native.CloseHandle(opened);
                if (candidate != null) candidate.Dispose();
            }
        }

        public void SetOptions(uint next)
        {
            if ((next & ~15u) != 0) throw new ArgumentException("Unknown trainer option.");
            if (!IsAttached)
            {
                if (next == 0) { ReleaseExitedSession(); return; }
                throw new InvalidOperationException("Attach to the running game first.");
            }
            if (recoveryRequired)
                throw new InvalidOperationException("An earlier change could not be fully restored. Select Detach to retry cleanup, or close the game.");
            if (next == options) return;
            if (!installed && next == 0) return;
            if (!installed) Install(next);
            else
            {
                using (new PausedThreads(process, new AddressRange[0]))
                {
                    VerifyInstalled();
                    try { WriteExact(handle, allocation + FlagsOffset, EncodeOptions(next)); }
                    catch (Exception changeError)
                    {
                        try { WriteExact(handle, allocation + FlagsOffset, EncodeOptions(options)); }
                        catch
                        {
                            recoveryRequired = true;
                            status = "The option state could not be verified. Select Detach, or close the game.";
                            throw new InvalidOperationException(status, changeError);
                        }
                        throw new InvalidOperationException("The requested change failed. The previous option settings were restored. " + changeError.Message, changeError);
                    }
                }
            }
            options = next;
            status = "Attached. Your selected options are active for this game session.";
        }

        private void Install(uint initialOptions)
        {
            IntPtr writable = Native.OpenProcess(WriteAccess, false, process.Id);
            if (writable == IntPtr.Zero) throw AccessError("Cannot enable cheats");
            IntPtr oldHandle = handle;
            handle = writable;
            bool keepWritable = false;
            long prepared = 0;
            HookDefinition[] preparedHooks = null;
            List<HookDefinition> touched = new List<HookDefinition>();
            try
            {
                prepared = AllocateNear(moduleBase, moduleSize);
                preparedHooks = MasterHookBuilder.Build(moduleBase, prepared, prepared + FlagsOffset);
                ValidatePlan(preparedHooks, moduleSize);
                VerifyCodeGuards(handle, moduleBase, preparedHooks, 0);
                foreach (HookDefinition hook in preparedHooks)
                {
                    ValidateDefinition(hook, moduleSize);
                    RequireBytes(handle, moduleBase + hook.SiteRva, hook.OriginalBytes, "The game code changed. No patch was installed.");
                    WriteExact(handle, prepared + hook.StubOffset, hook.StubBytes);
                }
                WriteExact(handle, prepared + FlagsOffset, EncodeOptions(initialOptions));
                uint previous;
                if (!Native.VirtualProtectEx(handle, new IntPtr(prepared), new UIntPtr(FlagsOffset), 0x20, out previous))
                    throw AccessError("Cannot protect trainer code");
                if (!Native.FlushInstructionCache(handle, new IntPtr(prepared), new UIntPtr(FlagsOffset)))
                    throw AccessError("Cannot flush trainer code");
                AddressRange[] hazards = preparedHooks.Select(h => new AddressRange(moduleBase + h.SiteRva, h.OriginalBytes.Length)).ToArray();
                using (new PausedThreads(process, hazards))
                {
                    try
                    {
                        VerifyCodeGuards(handle, moduleBase, preparedHooks, 0);
                        foreach (HookDefinition hook in preparedHooks)
                            RequireBytes(handle, moduleBase + hook.SiteRva, hook.OriginalBytes, "The game code changed during preparation.");
                        foreach (HookDefinition hook in preparedHooks)
                        {
                            touched.Add(hook);
                            WriteCode(moduleBase + hook.SiteRva, MakeJump(moduleBase + hook.SiteRva, prepared + hook.StubOffset, hook.OriginalBytes.Length));
                        }
                        foreach (HookDefinition hook in preparedHooks)
                            RequireBytes(handle, moduleBase + hook.SiteRva, MakeJump(moduleBase + hook.SiteRva, prepared + hook.StubOffset, hook.OriginalBytes.Length), "Trainer hook verification failed.");
                    }
                    catch (Exception installError)
                    {
                        bool restored = true;
                        foreach (HookDefinition hook in touched.AsEnumerable().Reverse())
                        {
                            try { WriteCode(moduleBase + hook.SiteRva, hook.OriginalBytes); }
                            catch { restored = false; }
                        }
                        foreach (HookDefinition hook in touched)
                        {
                            try { RequireBytes(handle, moduleBase + hook.SiteRva, hook.OriginalBytes, "Rollback verification failed."); }
                            catch { restored = false; }
                        }
                        if (!restored)
                        {
                            // Never release memory that a partially installed jump may still use.
                            try { WriteExact(handle, prepared + FlagsOffset, new byte[12]); } catch { }
                            allocation = prepared; hooks = preparedHooks; installed = true;
                            recoveryRequired = true; keepWritable = true; prepared = 0; options = 0;
                            Native.CloseHandle(oldHandle);
                            throw new InvalidOperationException("The change failed and cleanup is incomplete. Select Detach to retry, or close the game before closing the trainer. " + installError.Message, installError);
                        }
                        throw;
                    }
                }
                allocation = prepared; hooks = preparedHooks; installed = true; keepWritable = true;
                prepared = 0;
                Native.CloseHandle(oldHandle);
            }
            finally
            {
                if (prepared != 0) Native.VirtualFreeEx(handle, new IntPtr(prepared), UIntPtr.Zero, 0x8000);
                if (!keepWritable) { Native.CloseHandle(writable); handle = oldHandle; }
            }
        }

        public void Detach()
        {
            if (!IsAttached) { ReleaseExitedSession(); status = "Detached. All options are OFF."; return; }
            if (installed)
            {
                AddressRange[] hazards = hooks.Select(h => new AddressRange(moduleBase + h.SiteRva, h.OriginalBytes.Length))
                    .Concat(new[] { new AddressRange(allocation, FlagsOffset) }).ToArray();
                using (new PausedThreads(process, hazards))
                {
                    uint replay=ReplayStatus;
                    if(replay==2 || replay==200)
                        throw new InvalidOperationException(replay==2 ? "Finish the Oasis replay before detaching or closing this window." : "The scene context changed unexpectedly. Close the game before closing the trainer.");
                    if(replay==1) WriteExact(handle,allocation+MasterHookBuilder.ReplayControlOffset,new byte[4]);
                    VerifyRestorable();
                    try { WriteExact(handle, allocation + FlagsOffset, new byte[12]); }
                    catch (Exception disableError)
                    {
                        recoveryRequired = true;
                        status = "The option state could not be verified. Retry Detach, or close the game.";
                        throw new InvalidOperationException(status, disableError);
                    }
                    options = 0;
                    try
                    {
                        foreach (HookDefinition hook in hooks)
                        {
                            WriteCode(moduleBase + hook.SiteRva, hook.OriginalBytes);
                        }
                        foreach (HookDefinition hook in hooks) RequireBytes(handle, moduleBase + hook.SiteRva, hook.OriginalBytes, "Original code verification failed.");
                    }
                    catch
                    {
                        // A mixture of original code and disabled owned hooks is safe.
                        // Retain all resources so Detach can retry; never reactivate a cheat.
                        recoveryRequired = true;
                        throw;
                    }
                    // Retain this small allocation until game exit. A native routine can
                    // have a return address into a wrapper even when no thread RIP is
                    // currently inside it. Freeing on Detach would risk a stale return.
                }
            }
            CloseSession();
            status = "Detached. All options are OFF and the original game code is restored.";
        }

        public string ReplayReadiness()
        {
            if(!IsAttached)return "Attach to the game to check replay availability.";
            uint replay=ReplayStatus;
            if(replay==1)return "Replay requested. Switch to the game to let it start.";
            if(replay==2)return "Oasis scene is playing. Advance the dialogue in the game.";
            if(replay==200)return "The scene context changed. Close the game before closing this trainer.";
            if(replay==106)return "Complete the Oasis scene normally once before replaying it.";
            if(replay>=100)return "The replay request was rejected because the game state changed. Return to the map and try again.";
            try { VerifyReplayReady(false);return replay==3 ? "Replay finished and its temporary state was restored. Ready to replay again." : "Ready on Battlefield 29. Inventory, movement, and map progress are preserved."; }
            catch(Exception e){return e.Message;}
        }
        public bool CanReplay
        {
            get
            {
                if(!IsAttached||recoveryRequired)return false;
                try { uint s=ReplayStatus;if(s==1||s==2||s==200)return false;VerifyReplayReady(false);return true; }
                catch{return false;}
            }
        }
        private long VerifyReplayReady(bool validateScript)
        {
            long main=BitConverter.ToInt64(ReadExact(handle,moduleBase+0x2E53B8,8),0);
            if(main!=moduleBase+0x325460)throw new InvalidOperationException("Unexpected game state; replay is unavailable.");
            byte[] data=ReadExact(handle,main,0x168);
            int eventTableOffset=OasisReplayHookBuilder.EventTableOffset(BitConverter.ToUInt16(data,0x15E));
            if(eventTableOffset<0)throw new InvalidOperationException("Return to Battlefield 29 to replay the unlocked Oasis scene.");
            long progress=BitConverter.ToInt64(ReadExact(handle,moduleBase+0x2E7A40,8),0);
            if(progress!=moduleBase+0x3B2400)throw new InvalidOperationException("Unexpected gallery state; replay is unavailable.");
            if((ReadExact(handle,progress+0x3A,1)[0]&0x20)==0)
                throw new InvalidOperationException("Complete the Oasis scene normally once before replaying it.");
            if(BitConverter.ToInt32(ReadExact(handle,moduleBase+0x324C64,4),0)!=15 || ReadExact(handle,moduleBase+0x33E100,1)[0]!=4)
                throw new InvalidOperationException("Return to the normal tactical map, outside combat, menus, and dialogue.");
            if(data[0x167]!=0)throw new InvalidOperationException("Wait for your own turn before replaying the scene.");
            if(data[0x49]!=255||data[0x4A]!=255||data[0x2A]!=0)throw new InvalidOperationException("Finish the current selection or movement first.");
            long vm=BitConverter.ToInt64(ReadExact(handle,moduleBase+0x31B388,8),0);
            if(vm!=moduleBase+0x324F50)throw new InvalidOperationException("Unexpected scene interpreter.");
            byte[] state=ReadExact(handle,vm,0x1E0);
            if(BitConverter.ToUInt32(state,0x1B0)!=0 || BitConverter.ToInt64(state,0x1B8)!=vm+0x30 || BitConverter.ToUInt32(state,0x1DC)!=0x80000001)
                throw new InvalidOperationException("Finish the current event before replaying the Oasis scene.");
            long source=BitConverter.ToInt64(ReadExact(handle,moduleBase+0x324F48,8),0);
            if(source==0 || BitConverter.ToInt64(state,0x30)!=source || BitConverter.ToInt64(state,0x28)!=source+eventTableOffset)
                throw new InvalidOperationException("The expected Oasis script is not loaded.");
            byte[] unit=ReadExact(handle,moduleBase+0x323C60+56,56);
            int slot=unit[4];
            if((unit[0]&1)==0 || unit[0xA]==7 || BitConverter.ToUInt16(unit,0x12)==0 || BitConverter.ToUInt16(unit,0x12)>BitConverter.ToUInt16(unit,0x14) || slot>=42)
                throw new InvalidOperationException("Yggdra must be alive and available on this map.");
            byte[] map=ReadExact(handle,moduleBase+0x32A260+slot*0x124,0x124);
            if(BitConverter.ToUInt16(map,2)!=1 || map[4]!=slot || (map[0x10C]&1)==0 || (map[0x10C]&0xC0)!=0 || map[0x117]!=0)
                throw new InvalidOperationException("Yggdra's map identity could not be verified.");
            if(validateScript)ReadReplaySource(source);
            return source;
        }
        private byte[] ReadReplaySource(long source)
        {
            return ReadReplaySource(source, delegate(long address,int count) { return ReadExact(handle,address,count); });
        }
        internal static byte[] ReadReplaySource(long source,Func<long,int,byte[]> read)
        {
            if(source<=0 || read==null)throw new ArgumentException("Invalid replay source reader.");
            byte[] prefix=read(source,OasisReplayScript.SourceLength);
            int length=OasisReplayScript.GetSourceLength(prefix);
            byte[] result=prefix;
            if(length>prefix.Length)
            {
                byte[] tail=read(checked(source+prefix.Length),length-prefix.Length);
                if(tail==null || tail.Length!=length-prefix.Length)
                    throw new InvalidOperationException("The extended Oasis script is truncated.");
                result=new byte[length];
                Buffer.BlockCopy(prefix,0,result,0,prefix.Length);
                Buffer.BlockCopy(tail,0,result,prefix.Length,tail.Length);
            }
            OasisReplayScript.ValidateSource(result);
            return result;
        }
        public void ReplayOasis()
        {
            if(!IsAttached)throw new InvalidOperationException("Attach to the game first.");
            if(recoveryRequired)throw new InvalidOperationException("Detach or close the game to clear the earlier error first.");
            uint pending=ReplayStatus;
            if(pending==1||pending==2||pending==200)throw new InvalidOperationException("A replay is already pending or needs cleanup.");
            long source=VerifyReplayReady(true);
            byte[] script=OasisReplayScript.Build(ReadReplaySource(source));
            if(!installed)Install(options);
            using(new PausedThreads(process,new[]{new AddressRange(allocation+0x10000,0x8000)}))
            {
                if(VerifyReplayReady(true)!=source)throw new InvalidOperationException("The loaded scene changed during preparation.");
                VerifyInstalled();
                WriteExact(handle,allocation+MasterHookBuilder.ScriptOffset,script);
                WriteExact(handle,allocation+MasterHookBuilder.ReplayControlOffset,new byte[OasisReplayHookBuilder.ControlBytes]);
                WriteExact(handle,allocation+MasterHookBuilder.ReplayControlOffset,BitConverter.GetBytes(1u));
            }
            status="Oasis replay requested. Switch to the game to continue its dialogue.";
        }

        private void VerifyInstalled()
        {
            foreach (HookDefinition hook in hooks)
                RequireBytes(handle, moduleBase + hook.SiteRva, MakeJump(moduleBase + hook.SiteRva, allocation + hook.StubOffset, hook.OriginalBytes.Length),
                    "Another program changed a trainer hook. Close the game before closing the trainer; it will not overwrite unknown code.");
            VerifyCodeGuards(handle, moduleBase, hooks, allocation);
        }
        private static void VerifyCodeGuards(IntPtr processHandle, long origin, HookDefinition[] definitions, long ownedAllocation)
        {
            foreach (CodeGuard guard in LiveCodeGuards.All)
            {
                byte[] bytes = ReadExact(processHandle, origin + guard.Rva, guard.Length);
                NormalizeOwnedHooks(bytes, guard.Rva, definitions, origin, ownedAllocation);
                using (SHA256 sha = SHA256.Create())
                {
                    string actual = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
                    if (actual != guard.Sha256)
                        throw new InvalidOperationException("The game code does not match the supported build, or another trainer changed it. Detach older trainers before trying again.");
                }
            }
        }
        internal static void NormalizeOwnedHooks(byte[] region, int regionRva, HookDefinition[] definitions, long origin, long ownedAllocation)
        {
            if (ownedAllocation == 0) return;
            foreach (HookDefinition hook in definitions)
            {
                int offset = hook.SiteRva - regionRva;
                if (offset < 0 || offset + hook.OriginalBytes.Length > region.Length) continue;
                byte[] expected = MakeJump(origin + hook.SiteRva, ownedAllocation + hook.StubOffset, hook.OriginalBytes.Length);
                bool matches = true;
                for (int i = 0; i < expected.Length; i++) if (region[offset+i] != expected[i]) { matches = false; break; }
                if (matches) Buffer.BlockCopy(hook.OriginalBytes, 0, region, offset, hook.OriginalBytes.Length);
            }
        }
        private void VerifyRestorable()
        {
            foreach (HookDefinition hook in hooks)
            {
                byte[] current = ReadExact(handle, moduleBase + hook.SiteRva, hook.OriginalBytes.Length);
                byte[] owned = MakeJump(moduleBase + hook.SiteRva, allocation + hook.StubOffset, hook.OriginalBytes.Length);
                if (!current.SequenceEqual(hook.OriginalBytes) && !current.SequenceEqual(owned))
                    throw new InvalidOperationException("Another program changed the game code. Close the game before closing the trainer; unknown code will not be overwritten.");
            }
        }
        private static void ValidateDefinition(HookDefinition hook, int imageSize)
        {
            if (hook.SiteRva < 0x1000 || hook.SiteRva + hook.OriginalBytes.Length > imageSize || hook.OriginalBytes.Length < 5 ||
                hook.StubOffset < 0 || hook.StubOffset + hook.StubBytes.Length > FlagsOffset)
                throw new InvalidOperationException("Invalid trainer hook definition.");
        }
        internal static void ValidatePlan(HookDefinition[] definitions, int imageSize)
        {
            if (definitions == null || definitions.Length == 0) throw new InvalidOperationException("No trainer hooks were defined.");
            foreach (HookDefinition hook in definitions)
            {
                ValidateDefinition(hook, imageSize);
                if (!LiveCodeGuards.All.Any(g => hook.SiteRva >= g.Rva && hook.SiteRva + hook.OriginalBytes.Length <= g.Rva + g.Length))
                    throw new InvalidOperationException("A trainer hook has no complete code guard.");
            }
            for (int i=0; i<definitions.Length; i++)
                for (int j=i+1; j<definitions.Length; j++)
                {
                    HookDefinition left=definitions[i], right=definitions[j];
                    if (left.SiteRva < right.SiteRva+right.OriginalBytes.Length && right.SiteRva < left.SiteRva+left.OriginalBytes.Length)
                        throw new InvalidOperationException("Trainer patch sites overlap.");
                    if (left.StubOffset < right.StubOffset+right.StubBytes.Length && right.StubOffset < left.StubOffset+left.StubBytes.Length)
                        throw new InvalidOperationException("Trainer code blocks overlap.");
                }
        }
        private long AllocateNear(long origin, int imageSize)
        {
            long start = (origin + imageSize + 0xFFFF) & ~0xFFFFL;
            for (int i=0; i<8192; i++)
            {
                long desired = start + (long)i*0x10000;
                IntPtr found = Native.VirtualAllocEx(handle, new IntPtr(desired), new UIntPtr(AllocationSize), 0x3000, 0x04);
                if (found != IntPtr.Zero) return found.ToInt64();
                if (process.HasExited) throw new InvalidOperationException("The game closed during trainer preparation.");
            }
            throw new InvalidOperationException("No nearby memory was available for the trainer. Restart the game and try again.");
        }
        internal static byte[] MakeJump(long from, long to, int length)
        {
            long displacement = to - (from+5);
            if (length < 5 || displacement < Int32.MinValue || displacement > Int32.MaxValue) throw new InvalidOperationException("Trainer jump is out of range.");
            byte[] bytes = Enumerable.Repeat((byte)0x90,length).ToArray(); bytes[0] = 0xE9;
            Buffer.BlockCopy(BitConverter.GetBytes((int)displacement),0,bytes,1,4); return bytes;
        }
        private void WriteCode(long address, byte[] bytes)
        {
            uint previous;
            if (!Native.VirtualProtectEx(handle,new IntPtr(address),new UIntPtr((uint)bytes.Length),0x40,out previous)) throw AccessError("Cannot make the hook writable");
            try { WriteExact(handle,address,bytes); }
            finally
            {
                uint unused;
                if (!Native.VirtualProtectEx(handle,new IntPtr(address),new UIntPtr((uint)bytes.Length),previous,out unused)) throw AccessError("Cannot restore game memory protection");
                if (!Native.FlushInstructionCache(handle,new IntPtr(address),new UIntPtr((uint)bytes.Length))) throw AccessError("Cannot flush the game code cache");
            }
        }
        private static byte[] ReadExact(IntPtr processHandle, long address, int count)
        {
            byte[] bytes = new byte[count]; IntPtr read;
            if (!Native.ReadProcessMemory(processHandle,new IntPtr(address),bytes,count,out read) || read.ToInt64()!=count) throw AccessError("Cannot read the game memory");
            return bytes;
        }
        private static void WriteExact(IntPtr processHandle, long address, byte[] bytes)
        {
            IntPtr written;
            if (!Native.WriteProcessMemory(processHandle,new IntPtr(address),bytes,bytes.Length,out written) || written.ToInt64()!=bytes.Length) throw AccessError("Cannot write the trainer change");
            RequireBytes(processHandle,address,bytes,"Trainer memory verification failed.");
        }
        private static void RequireBytes(IntPtr processHandle,long address,byte[] expected,string message)
        {
            if (!ReadExact(processHandle,address,expected.Length).SequenceEqual(expected)) throw new InvalidOperationException(message);
        }
        private static Exception AccessError(string action)
        {
            int code=Marshal.GetLastWin32Error();
            return new InvalidOperationException(action+": "+new Win32Exception(code).Message+(code==5 ? ". If the game is elevated, run the trainer at the same privilege level." : ""));
        }
        private void ReleaseExitedSession() { if (process != null && !IsAttached) CloseSession(); }
        private void CloseSession()
        {
            if (handle!=IntPtr.Zero) Native.CloseHandle(handle);
            if (process!=null) process.Dispose();
            process=null;handle=IntPtr.Zero;moduleBase=0;moduleSize=0;allocation=0;hooks=null;installed=false;recoveryRequired=false;options=0;
        }
        public void Dispose() { Detach(); }

        private struct AddressRange
        {
            public long Start, End;
            public AddressRange(long start,int length) { Start=start;End=start+length; }
            public bool Contains(long address) { return address>=Start && address<End; }
        }
        private sealed class PausedThreads : IDisposable
        {
            private readonly List<IntPtr> threads = new List<IntPtr>();
            public PausedThreads(Process target,AddressRange[] hazards)
            {
                try
                {
                    HashSet<int> seen=new HashSet<int>(); bool stable=false;
                    for(int pass=0;pass<4;pass++)
                    {
                        target.Refresh(); bool added=false;
                        foreach(ProcessThread thread in target.Threads)
                        {
                            if(!seen.Add(thread.Id)) continue;
                            IntPtr opened=Native.OpenThread(0x0002|0x0008|0x0040,false,(uint)thread.Id);
                            if(opened==IntPtr.Zero)
                            {
                                int error=Marshal.GetLastWin32Error();
                                if(error==87 || error==1168) continue;
                                throw AccessError("Cannot pause a game thread safely");
                            }
                            if(Native.SuspendThread(opened)==UInt32.MaxValue) { Native.CloseHandle(opened); throw AccessError("Cannot pause a game thread safely"); }
                            threads.Add(opened);added=true;
                        }
                        if(!added) { stable=true;break; }
                    }
                    if(!stable) throw new InvalidOperationException("The game is changing threads. Try again in a moment.");
                    foreach(IntPtr thread in threads)
                    {
                        long instruction=ReadInstructionPointer(thread);
                        if(hazards.Any(r=>r.Contains(instruction)))
                            throw new InvalidOperationException("The game was inside a trainer routine. Keep it paused and try the action again.");
                    }
                }
                catch { Dispose();throw; }
            }
            private static long ReadInstructionPointer(IntPtr thread)
            {
                IntPtr raw=Marshal.AllocHGlobal(1232+16);
                try
                {
                    IntPtr aligned=new IntPtr((raw.ToInt64()+15)&~15L);
                    Marshal.Copy(new byte[1232],0,aligned,1232);
                    Marshal.WriteInt32(aligned,0x30,0x00100001);
                    if(!Native.GetThreadContext(thread,aligned)) throw AccessError("Cannot inspect a paused game thread");
                    return Marshal.ReadInt64(aligned,0xF8);
                }
                finally { Marshal.FreeHGlobal(raw); }
            }
            public void Dispose()
            {
                for(int i=threads.Count-1;i>=0;i--) { Native.ResumeThread(threads[i]);Native.CloseHandle(threads[i]); }
                threads.Clear();
            }
        }
        private static class Native
        {
            [DllImport("kernel32.dll",SetLastError=true)] public static extern IntPtr OpenProcess(uint access,bool inherit,int id);
            [DllImport("kernel32.dll",SetLastError=true)] public static extern bool ReadProcessMemory(IntPtr process,IntPtr address,byte[] buffer,int size,out IntPtr read);
            [DllImport("kernel32.dll",SetLastError=true)] public static extern bool WriteProcessMemory(IntPtr process,IntPtr address,byte[] buffer,int size,out IntPtr written);
            [DllImport("kernel32.dll",SetLastError=true)] public static extern IntPtr VirtualAllocEx(IntPtr process,IntPtr address,UIntPtr size,uint allocationType,uint protection);
            [DllImport("kernel32.dll",SetLastError=true)] public static extern bool VirtualFreeEx(IntPtr process,IntPtr address,UIntPtr size,uint type);
            [DllImport("kernel32.dll",SetLastError=true)] public static extern bool VirtualProtectEx(IntPtr process,IntPtr address,UIntPtr size,uint protection,out uint previous);
            [DllImport("kernel32.dll",SetLastError=true)] public static extern bool FlushInstructionCache(IntPtr process,IntPtr address,UIntPtr size);
            [DllImport("kernel32.dll",SetLastError=true)] public static extern IntPtr OpenThread(uint access,bool inherit,uint id);
            [DllImport("kernel32.dll",SetLastError=true)] public static extern uint SuspendThread(IntPtr thread);
            [DllImport("kernel32.dll",SetLastError=true)] public static extern uint ResumeThread(IntPtr thread);
            [DllImport("kernel32.dll",SetLastError=true)] public static extern bool GetThreadContext(IntPtr thread,IntPtr context);
            [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr handle);
        }
    }
}
