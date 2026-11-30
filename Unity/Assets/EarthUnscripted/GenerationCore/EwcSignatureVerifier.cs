using System;
using System.Runtime.InteropServices;

namespace EarthUnscripted.Generation
{
    /// <summary>
    /// macOS platform adapter for CryptoKit Ed25519. The portable reader accepts
    /// a verifier delegate so other hosts can supply their audited implementation.
    /// Unsupported/missing backends refuse verification; no checksum-only fallback.
    /// </summary>
    public static class EwcSignatureVerifier
    {
        [DllImport("EarthUnscriptedEwcCrypto", EntryPoint = "ewc_verify_ed25519", CallingConvention = CallingConvention.Cdecl)]
        static extern int VerifyNative(byte[] key, int keyLength, byte[] message, int messageLength, byte[] signature, int signatureLength);

        public static bool Verify(byte[] key, byte[] message, byte[] signature)
        {
            if (key == null || key.Length != 32 || message == null || signature == null || signature.Length != 64) return false;
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                throw new PlatformNotSupportedException("EWC Ed25519 backend is currently implemented for macOS only");
            return VerifyNative(key, key.Length, message, message.Length, signature, signature.Length) == 1;
        }
    }
}
