using System.Security.AccessControl;
using System.Security.Principal;

namespace BdsManager;

/// <summary>
/// With the service on, Windows starts what is in BDS Manager's folder by itself. A folder on a drive such as D: can normally
/// be changed by everyone who signs in to the PC, who could then put another program there. So groups that anyone is in may
/// only read it. Users and groups that were given access by name keep it.
/// </summary>
internal static class FolderLock
{
    private const int Read = (int)(FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize);
    private const int GenericRead = unchecked((int)0x80000000), GenericExecute = 0x20000000, GenericAll = 0x10000000;

    /// <summary>Whether the folder is BDS Manager's own. Not a whole drive, the desktop or the like: others may keep things there.</summary>
    public static bool CanLock(string folder) => Instances.ToDelete(folder, []) != null;

    /// <param name="before">The file that keeps how it was.</param>
    public static bool Lock(string folder, SecurityIdentifier user, string before)
    {
        if (!CanLock(folder)) return false;
        var directory = new DirectoryInfo(folder);
        var now = directory.GetAccessControl(AccessControlSections.Access);
        // Locked already: what is kept is how it was before that. After a move to another drive it isn't, and is noted again.
        if (!now.AreAccessRulesProtected || !File.Exists(before)) File.WriteAllText(before, now.GetSecurityDescriptorSddlForm(AccessControlSections.Access));

        const AceFlags everywhere = AceFlags.ContainerInherit | AceFlags.ObjectInherit;
        SecurityIdentifier[] full = [user, new(WellKnownSidType.LocalSystemSid, null), new(WellKnownSidType.BuiltinAdministratorsSid, null)];
        List<CommonAce> aces = [];
        foreach (var ace in new RawSecurityDescriptor(now.GetSecurityDescriptorBinaryForm(), 0).DiscretionaryAcl!.OfType<CommonAce>())
        {
            var who = ace.SecurityIdentifier;
            var allows = ace.AceQualifier == AceQualifier.AccessAllowed;
            if (allows && full.Contains(who)) continue; // below, with everything
            if (who.IsWellKnown(WellKnownSidType.CreatorOwnerSid) || who.IsWellKnown(WellKnownSidType.CreatorGroupSid)) continue;
            var mask = ace.AccessMask;
            if (allows && IsAnyone(who))
            {
                if ((mask & (GenericRead | GenericExecute | GenericAll)) != 0) mask |= Read;
                mask &= Read;
                if (mask == 0) continue;
            }
            aces.Add(new CommonAce(ace.AceFlags & ~AceFlags.Inherited, ace.AceQualifier, mask, who, false, null));
        }
        aces.AddRange(full.Select(who => new CommonAce(everywhere, AceQualifier.AccessAllowed, (int)FileSystemRights.FullControl, who, false, null)));

        var acl = new RawAcl(GenericAcl.AclRevision, aces.Count);
        foreach (var ace in aces.OrderBy(a => a.AceQualifier == AceQualifier.AccessDenied ? 0 : 1)) acl.InsertAce(acl.Count, ace);
        Set(directory, new RawSecurityDescriptor(ControlFlags.DiscretionaryAclPresent | ControlFlags.DiscretionaryAclProtected | ControlFlags.SelfRelative, null, null, null, acl).GetSddlForm(AccessControlSections.Access));
        return true;
    }

    /// <summary>As it was before <see cref="Lock"/>.</summary>
    public static void Unlock(string folder, string before)
    {
        if (!File.Exists(before)) return;
        var sddl = File.ReadAllText(before).Trim();
        var directory = new DirectoryInfo(folder);
        if (directory.GetAccessControl(AccessControlSections.Access).AreAccessRulesProtected) Set(directory, sddl);
        File.Delete(before);
    }

    private static void Set(DirectoryInfo directory, string sddl)
    {
        var security = new DirectorySecurity();
        security.SetSecurityDescriptorSddlForm(sddl, AccessControlSections.Access);
        directory.SetAccessControl(security);
    }

    /// <summary>A group that people are in without anyone having decided that they may use BDS Manager.</summary>
    private static bool IsAnyone(SecurityIdentifier who) => new[]
    {
        WellKnownSidType.WorldSid, WellKnownSidType.AuthenticatedUserSid, WellKnownSidType.BuiltinUsersSid, WellKnownSidType.BuiltinGuestsSid,
        WellKnownSidType.InteractiveSid, WellKnownSidType.NetworkSid, WellKnownSidType.LocalSid, WellKnownSidType.BatchSid, WellKnownSidType.ServiceSid,
        WellKnownSidType.AnonymousSid, WellKnownSidType.AccountDomainUsersSid, WellKnownSidType.AccountGuestSid, WellKnownSidType.WinBuiltinAnyPackageSid,
    }.Any(who.IsWellKnown);
}
