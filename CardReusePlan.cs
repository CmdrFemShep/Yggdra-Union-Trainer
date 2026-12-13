using System;
using System.Security.Cryptography;

namespace YggdraTrainer
{
    // Pure patch metadata. This class never opens a process or a file.
    // Native selection stores card ID | 80h into the selected deck record.
    // Keeping only the seven ID bits prevents exhaustion; selection, movement
    // allowance, deck copying, and turn transitions remain native.
    internal static class CardReusePlan
    {
        internal const int SiteRva = 0xBD73E;
        internal static readonly byte[] Original = { 0x0C, 0x80 };
        internal static readonly byte[] Replacement = { 0x24, 0x7F };
        internal const int GuardRva = 0xBD170;
        internal const int GuardLength = 0xC42;
        internal const string GuardSha256 = "93d641d2696c307889ecd6bf78aacb3a9c769b28af7328ed86e0292803be3097";

        internal static void ValidateOriginal(byte[] functionBytes)
        {
            if (functionBytes == null || functionBytes.Length != GuardLength)
                throw new InvalidOperationException("Unexpected card-selection code length.");
            string actual;
            using (SHA256 sha = SHA256.Create())
                actual = BitConverter.ToString(sha.ComputeHash(functionBytes)).Replace("-", "").ToLowerInvariant();
            if (!String.Equals(actual, GuardSha256, StringComparison.Ordinal))
                throw new InvalidOperationException("The card-selection code does not match the supported build.");
            int offset = SiteRva - GuardRva;
            for (int i = 0; i < Original.Length; i++)
                if (functionBytes[offset + i] != Original[i])
                    throw new InvalidOperationException("The card-consumption instruction has changed.");
        }
    }
}
