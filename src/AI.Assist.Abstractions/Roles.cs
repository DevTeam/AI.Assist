namespace AI.Assist.Abstractions;

/// <summary>
/// How a project or a file is used in the repository. The values are a part of the map format, so they
/// are constants of the contract: a reader compares a role with one of them, and a typo in the name of
/// a role would silently describe a project as something it is not.
/// </summary>
public interface IMapRoles
{
    const string Source = "src";
    const string Test = "test";
    const string Document = "docs";
    const string Other = "other";
}
