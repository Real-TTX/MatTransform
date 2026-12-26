namespace MatTransform.Core.Rights;

/// <summary>What somebody is. The numbers are stored.</summary>
public enum AppRole
{
    /// <summary>Sees everything and downloads files.</summary>
    Viewer = 0,

    /// <summary>Brings files in, checks them and puts them out.</summary>
    Checker = 1,

    /// <summary>Also changes profiles, targets and rules.</summary>
    Editor = 2,

    /// <summary>Also manages people and the settings.</summary>
    Administrator = 3,
}

/// <summary>What a role allows. Looking at things needs no right, only a sign-in.</summary>
public enum Right
{
    /// <summary>Files: upload, answer questions, put out, delete.</summary>
    Deliver,

    /// <summary>Profiles, targets, outputs and rules.</summary>
    EditProfiles,

    /// <summary>People, settings, backup, log.</summary>
    Manage,
}

public static class RoleRights
{
    public static bool Has(this AppRole role, Right right) => role switch
    {
        AppRole.Administrator => true,
        AppRole.Editor => right is Right.Deliver or Right.EditProfiles,
        AppRole.Checker => right == Right.Deliver,
        _ => false,
    };
}
