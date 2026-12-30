using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;

namespace BdsManager.Service;

/// <summary>Who may look at a process of the service.</summary>
internal static class ProcessRights
{
    private const uint DaclSecurityInformation = 4;
    private const int QueryLimitedInformation = 0x1000, Synchronize = 0x100000;

    /// <summary>These users may read its times and memory, and wait for its end: no more than that. It is no problem if it fails.</summary>
    public static void LetRead(Process process, IEnumerable<SecurityIdentifier> users)
    {
        try
        {
            GetKernelObjectSecurity(process.SafeHandle, DaclSecurityInformation, null, 0, out var size);
            var bytes = new byte[size];
            if (size == 0 || !GetKernelObjectSecurity(process.SafeHandle, DaclSecurityInformation, bytes, size, out _)) return;
            var security = new RawSecurityDescriptor(bytes, 0);
            var acl = security.DiscretionaryAcl ?? new RawAcl(GenericAcl.AclRevision, 1);
            foreach (var user in users)
                acl.InsertAce(acl.Count, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, QueryLimitedInformation | Synchronize, user, false, null));
            security.DiscretionaryAcl = acl;
            var changed = new byte[security.BinaryLength];
            security.GetBinaryForm(changed, 0);
            SetKernelObjectSecurity(process.SafeHandle, DaclSecurityInformation, changed);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException) { }
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetKernelObjectSecurity(SafeHandle handle, uint information, byte[]? descriptor, int length, out int needed);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool SetKernelObjectSecurity(SafeHandle handle, uint information, byte[] descriptor);
}
