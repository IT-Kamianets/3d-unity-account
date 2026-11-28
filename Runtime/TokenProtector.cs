using System;
using System.Runtime.InteropServices;
using System.Text;

namespace ITKamianets.Engine.Account
{
    /// <summary>
    /// Keeps the saved refresh token unreadable to other users and other machines. On Windows it is encrypted with DPAPI
    /// for the current Windows user before it goes into <c>EngineStorage</c> (the registry for PlayerPrefs). Elsewhere it is
    /// stored as before: Android and iOS keep app data private to the app, and their keystores need a native plugin.
    /// A token saved by an older version (plain text) is still read, and saved protected the next time.
    /// </summary>
    public static class TokenProtector
    {
        const string Prefix = "dpapi:";

        /// <summary>True when tokens are encrypted on this platform.</summary>
        public static bool Available
        {
            get
            {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
                return true;
#else
                return false;
#endif
            }
        }

        /// <summary>The text to store for <paramref name="token"/>.</summary>
        public static string Protect(string token)
        {
            if (string.IsNullOrEmpty(token) || !Available) return token ?? "";
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            try
            {
                var data = Dpapi.Protect(Encoding.UTF8.GetBytes(token));
                return data != null ? Prefix + Convert.ToBase64String(data) : token;
            }
            catch (Exception)
            {
                return token;
            }
#else
            return token;
#endif
        }

        /// <summary>The token from stored text. Empty when it cannot be read (for example, copied from another Windows user).</summary>
        public static string Unprotect(string stored)
        {
            if (string.IsNullOrEmpty(stored)) return "";
            if (!stored.StartsWith(Prefix, StringComparison.Ordinal)) return stored;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            try
            {
                var data = Dpapi.Unprotect(Convert.FromBase64String(stored.Substring(Prefix.Length)));
                return data != null ? Encoding.UTF8.GetString(data) : "";
            }
            catch (Exception)
            {
                return "";
            }
#else
            return "";
#endif
        }

        /// <summary>True when <paramref name="stored"/> is a plain token saved by an older version.</summary>
        public static bool IsPlain(string stored) => !string.IsNullOrEmpty(stored) && !stored.StartsWith(Prefix, StringComparison.Ordinal);

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        static class Dpapi
        {
            [StructLayout(LayoutKind.Sequential)]
            struct Blob
            {
                public int cbData;
                public IntPtr pbData;
            }

            const int UiForbidden = 0x1;

            [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
            static extern bool CryptProtectData(ref Blob dataIn, string description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref Blob dataOut);

            [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
            static extern bool CryptUnprotectData(ref Blob dataIn, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref Blob dataOut);

            [DllImport("kernel32.dll")]
            static extern IntPtr LocalFree(IntPtr memory);

            public static byte[] Protect(byte[] plain) => Run(plain, true);

            public static byte[] Unprotect(byte[] cipher) => Run(cipher, false);

            static byte[] Run(byte[] input, bool protect)
            {
                var inBlob = new Blob { cbData = input.Length, pbData = Marshal.AllocHGlobal(input.Length) };
                var outBlob = new Blob();
                try
                {
                    Marshal.Copy(input, 0, inBlob.pbData, input.Length);
                    var ok = protect
                        ? CryptProtectData(ref inBlob, "ITKamianets account", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, ref outBlob)
                        : CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, ref outBlob);
                    if (!ok || outBlob.pbData == IntPtr.Zero) return null;
                    var output = new byte[outBlob.cbData];
                    Marshal.Copy(outBlob.pbData, output, 0, outBlob.cbData);
                    return output;
                }
                finally
                {
                    Marshal.FreeHGlobal(inBlob.pbData);
                    if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
                }
            }
        }
#endif
    }
}
