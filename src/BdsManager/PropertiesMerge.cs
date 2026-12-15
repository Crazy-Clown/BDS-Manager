namespace BdsManager;

/// <summary>
/// The result of bringing server.properties up to a new server version: the new version's file (its comments, order
/// and new settings) with the user's settings put back in, each line exactly as they had it.
/// </summary>
/// <param name="Content">The merged file.</param>
/// <param name="Added">Settings the user's file didn't have, as "key=value".</param>
/// <param name="NotInNewVersion">The user's settings that the new file no longer mentions. They're kept, at the end.</param>
/// <param name="DifferentFromDefault">The user's values that aren't the new version's default, as "key=value (default x)".</param>
public sealed record PropertiesMerge(
    string Content,
    IReadOnlyList<string> Added,
    IReadOnlyList<string> NotInNewVersion,
    IReadOnlyList<string> DifferentFromDefault)
{
    public const string KeptHeading = "# Kept from your previous server.properties (not in this version's file):";
}
