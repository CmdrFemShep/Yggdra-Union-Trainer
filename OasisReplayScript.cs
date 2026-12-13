using System;
using System.Collections.Generic;
using System.Security.Cryptography;

namespace YggdraTrainer
{
    // Pure builder for a private replay copy of the already-loaded script.
    // No file, process, network, save, or asset access occurs here.
    internal static class OasisReplayScript
    {
        internal const int SourceLength = 49932;
        internal const int TimingSourceLength = SourceLength + 19;
        internal const int BridgeOffset = TimingSourceLength;
        internal const int BridgeLength = 15;
        internal const int ParentOffset = BridgeOffset + BridgeLength;
        internal const int ParentLength = 16;
        // Original caller boundary, used only to validate the supported source.
        // Replay execution uses the private parent at ParentOffset instead.
        internal const int ParentReturnOffset = 0xA780;
        internal const int SceneStartOffset = 0xAC98;
        internal const int SceneReturnOffset = 0xB077;
        internal const string OriginalSourceSha256 = "103e1192e6b945123f467d5a1509bf8fc6237bac0f02ef6c584fcfdd2bd8941a";
        internal const string PatchedSourceSha256 = "b253da43b92e10c37ee868c41e22d5b3ea231743a90d1e2b9c61a9c82ff1bd36";
        internal const string TimingSourceSha256 = "47d59e80837962894ccc8ad841862e2572627be4f91f33b10a207579f6cb5e3b";
        internal const string TimingPrefixSha256 = "d6ba10685df0019b28301b77a69d779a42e21bdf857efea92a80e8825057e34d";
        internal const string ReactionSourceSha256 = "4896446c26dac3410451290eddec4e9101684d1b7d3a58f305c67aeffdea35fe";

        // The host probes only the legacy length first. It may read the extra
        // 19 bytes only after this exact prefix identifies the timing variant.
        internal static int GetSourceLength(byte[] prefix)
        {
            if (prefix == null || prefix.Length != SourceLength)
                throw new InvalidOperationException("The loaded oasis script has an unsupported prefix length.");
            string hash = Sha256(prefix);
            if (hash == OriginalSourceSha256 || hash == PatchedSourceSha256 || hash == ReactionSourceSha256) return SourceLength;
            if (hash == TimingPrefixSha256) return TimingSourceLength;
            throw new InvalidOperationException("The loaded oasis script does not match a supported Oasis artwork patch.");
        }

        internal static byte[] Build(byte[] source)
        {
            ValidateSource(source);
            byte[] replay = new byte[BridgeOffset + BridgeLength + ParentLength];
            Buffer.BlockCopy(source, 0, replay, 0, source.Length);
            // Legacy sources retain zero padding before the fixed bridge. The
            // timing variant occupies those bytes with its native subroutine.

            // Jump past each complete item popup (57/59/58); the second jump
            // also bypasses the following unit-status reset (8C). Existing
            // native offsets and all remaining source bytes are preserved.
            WriteJump(replay, 0xAF41, 0xAF50);
            WriteJump(replay, 0xAF8A, 0xAF9E);

            // Preserve the native location-event preamble: camera-to-actor
            // (86), wait-camera (51), and the event's flag25 (12).
            Buffer.BlockCopy(source, 0xAC6F, replay, BridgeOffset, 9);
            WriteJump(replay, BridgeOffset + 9, SceneStartOffset);

            // Replay returns to visual/modal cleanup only. The original
            // caller's preceding ScriptLib routines can advance equipment or
            // other tactical state, so those routines are deliberately absent.
            Buffer.BlockCopy(source, 0xA790, replay, ParentOffset, ParentLength);

            for (int i = 0; i < source.Length; i++)
                if (!InRange(i, 0xAF41, 6) && !InRange(i, 0xAF8A, 6) && replay[i] != source[i])
                    throw new InvalidOperationException("Unexpected change outside the replay jump prefixes.");
            RequireJump(replay, 0xAF41, 0xAF50);
            RequireJump(replay, 0xAF8A, 0xAF9E);
            RequireJump(replay, BridgeOffset + 9, SceneStartOffset);
            return replay;
        }

        internal static void ValidateSource(byte[] source)
        {
            if (source == null || (source.Length != SourceLength && source.Length != TimingSourceLength))
                throw new InvalidOperationException("The loaded oasis script has an unsupported length.");
            string hash = Sha256(source);
            bool legacy = source.Length == SourceLength && (hash == OriginalSourceSha256 || hash == PatchedSourceSha256);
            bool timing = source.Length == TimingSourceLength && hash == TimingSourceSha256;
            bool reaction = source.Length == SourceLength && hash == ReactionSourceSha256;
            if (!legacy && !timing && !reaction)
                throw new InvalidOperationException("The loaded oasis script does not match the supported original or Oasis artwork patch.");

            if (reaction)
            {
                // Corrected cues: leave Mint as its original dialogue command,
                // then display the existing72/73 overrides at !? and scream.
                RequireBytes(source, 0xADF5, 0x46, 0x07, 0x00, 0x31, 0xBE, 0x00, 0x00);
                RequireBytes(source, 0xAE20, 0x2B, 0x06, 0x01, 0x00, 0x48, 0x00);
                RequireBytes(source, 0xAE2B, 0x01);
                RequireBytes(source, 0xAE3C, 0x2B, 0x06, 0x01, 0x00, 0x49, 0x00);
                RequireBytes(source, 0xAE47, 0x01);
            }

            if (timing)
            {
                RequireBytes(source, 0xADF5, 0x07, 0x07, 0x00, 0x0C, 0xC3, 0x00, 0x00);
                RequireBytes(source, 0xAE47, 0x01);
                RequireBytes(source, SourceLength, 0x42, 0x0A, 0x00, 0x48, 0x00, 0x01, 0x00, 0x00, 0x00, 0x05,
                             0x46, 0x07, 0x00, 0x31, 0xBE, 0x00, 0x00, 0x06, 0x02);
                CommandBoundaries(source, SourceLength, TimingSourceLength);
            }

            RequireBytes(source, 0xAC6F, 0x86, 0x03, 0x02, 0x51, 0x02, 0x12, 0x04, 0x19, 0x01);
            RequireBytes(source, 0xAC98, 0x46, 0x05, 0x02, 0xED, 0x00);
            RequireBytes(source, 0xAF41, 0x57, 0x08, 0x00, 0x00, 0x1A, 0x00, 0x00, 0x00,
                         0x59, 0x05, 0x01, 0x00, 0x01, 0x58, 0x02);
            RequireBytes(source, 0xAF8A, 0x57, 0x08, 0xB7, 0x00, 0x00, 0x00, 0x00, 0x00,
                         0x59, 0x05, 0x01, 0x00, 0x01, 0x58, 0x02, 0x8C, 0x05, 0x01, 0x00, 0x00);
            RequireBytes(source, 0xAF50, 0x12, 0x04, 0x1D, 0x00);
            RequireBytes(source, 0xAF9E, 0x05, 0x06, 0x75, 0xB0, 0x00, 0x00);
            RequireBytes(source, 0xB075, 0x43, 0x02, 0x06, 0x02);
            RequireBytes(source, 0xA779, 0x07, 0x07, 0x00, 0x53, 0xAC, 0x00, 0x00);
            RequireBytes(source, ParentReturnOffset, 0x07, 0x04, 0x0B, 0x05,
                         0x07, 0x04, 0x0B, 0x0A, 0x07, 0x04, 0x0B, 0x0C, 0x07, 0x04, 0x0B, 0x09);
            RequireBytes(source, 0xA79E, 0x01, 0x02);
            RequireBytes(source, 0xA790, 0x12, 0x04, 0x03, 0x00, 0x0C, 0x03, 0x00,
                         0xBA, 0x03, 0x00, 0x43, 0x02, 0x41, 0x02, 0x01, 0x02);

            // Confirm every modified/target instruction is an original record
            // boundary. This scene range contains ordinary length-prefixed
            // records; unlike the time switch at AC53 it has no inline tables.
            HashSet<int> boundaries = CommandBoundaries(source, SceneStartOffset, 0xB079);
            foreach (int offset in new[] { 0xAF41, 0xAF49, 0xAF4E, 0xAF50, 0xAF8A, 0xAF92, 0xAF97, 0xAF99, 0xAF9E, 0xB075, SceneReturnOffset })
                if (!boundaries.Contains(offset))
                    throw new InvalidOperationException("An oasis replay target is not a command boundary.");
            CommandBoundaries(source, ParentReturnOffset, 0xA7A0);
        }

        internal static string Sha256(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        private static HashSet<int> CommandBoundaries(byte[] bytes, int start, int end)
        {
            var result = new HashSet<int>();
            int cursor = start;
            while (cursor < end)
            {
                if (cursor + 1 >= bytes.Length) throw new InvalidOperationException("Truncated script command.");
                int length = bytes[cursor + 1];
                if (length < 2 || cursor + length > end) throw new InvalidOperationException("Invalid script command length.");
                result.Add(cursor);
                cursor += length;
            }
            if (cursor != end) throw new InvalidOperationException("Script boundary mismatch.");
            return result;
        }

        private static bool InRange(int value, int start, int length) { return value >= start && value < start + length; }
        private static void WriteJump(byte[] bytes, int offset, int target)
        {
            bytes[offset] = 0x05;
            bytes[offset + 1] = 0x06;
            for (int i = 0; i < 4; i++) bytes[offset + 2 + i] = (byte)((uint)target >> (8 * i));
        }
        private static void RequireJump(byte[] bytes, int offset, int target)
        {
            if (bytes[offset] != 0x05 || bytes[offset + 1] != 0x06 || BitConverter.ToInt32(bytes, offset + 2) != target)
                throw new InvalidOperationException("Replay jump verification failed.");
        }
        private static void RequireBytes(byte[] bytes, int offset, params byte[] expected)
        {
            if (offset < 0 || offset + expected.Length > bytes.Length) throw new InvalidOperationException("Script validation range is invalid.");
            for (int i = 0; i < expected.Length; i++)
                if (bytes[offset + i] != expected[i]) throw new InvalidOperationException("Unexpected oasis instruction at " + offset.ToString("X") + ".");
        }
    }
}
