using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace ForcepointNotify.Health;

/// <summary>
/// Authenticode check for downloaded installers: Windows must trust the signature (WinVerifyTrust) and the signer's
/// name must contain the vendor from health.yaml. A file planted or swapped in blob storage is refused.
/// </summary>
public static class Signature
{
    /// <summary>Null when the file is signed by <paramref name="vendor"/>; otherwise why not.</summary>
    public static string? Problem(string file, string vendor, out string? signer)
    {
        signer = null;
        int trust = Verify(file);
        if (trust != 0) return $"its signature is not valid or not trusted (WinVerifyTrust 0x{trust:X8})";
        try
        {
#pragma warning disable SYSLIB0057 // the only API that reads the Authenticode signer of a file
            using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(file));
#pragma warning restore SYSLIB0057
            signer = cert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);
            // Starts with, not contains: "CrowdStrike, Inc." passes, "Not CrowdStrike Ltd" doesn't.
            if (signer.StartsWith(vendor, StringComparison.OrdinalIgnoreCase) || OrgOf(cert.Subject).StartsWith(vendor, StringComparison.OrdinalIgnoreCase))
                return null;
            return $"it is signed by '{signer}', not {vendor}";
        }
        catch (System.Security.Cryptography.CryptographicException e)
        {
            return $"its signer could not be read ({e.Message})";
        }
    }

    private static string OrgOf(string subject)
    {
        foreach (var part in subject.Split(", "))
            if (part.StartsWith("O=", StringComparison.OrdinalIgnoreCase)) return part[2..].Trim('"');
        return "";
    }

    private static int Verify(string file)
    {
        var fileInfo = new WINTRUST_FILE_INFO
        {
            cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
            pcwszFilePath = file,
        };
        IntPtr pFile = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
        try
        {
            Marshal.StructureToPtr(fileInfo, pFile, false);
            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = 2,              // WTD_UI_NONE
                fdwRevocationChecks = 0,     // WTD_REVOKE_NONE: no network wait on PCs that are offline or behind a proxy
                dwUnionChoice = 1,           // WTD_CHOICE_FILE
                pFile = pFile,
                dwStateAction = 1,           // WTD_STATEACTION_VERIFY
                dwProvFlags = 0x1000,        // WTD_CACHE_ONLY_URL_RETRIEVAL
            };
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
            int result = WinVerifyTrust(new IntPtr(-1), ref action, ref data);
            data.dwStateAction = 2; // WTD_STATEACTION_CLOSE
            WinVerifyTrust(new IntPtr(-1), ref action, ref data);
            return result;
        }
        finally
        {
            Marshal.DestroyStructure<WINTRUST_FILE_INFO>(pFile);
            Marshal.FreeHGlobal(pFile);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid pgActionID, ref WINTRUST_DATA pWVTData);
}
