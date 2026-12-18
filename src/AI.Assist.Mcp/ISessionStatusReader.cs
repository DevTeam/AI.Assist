namespace AI.Assist.Mcp;

/// <summary>
/// What the session can say about a repository without compiling anything: the maps the last build
/// left and the snapshot a person published. It reads files, so it answers in milliseconds and never
/// depends on a project evaluation, an SDK or a restore.
/// </summary>
public interface ISessionStatusReader
{
    /// <summary>
    /// The status of a repository. A directory whose build wrote no map is not an error: the status
    /// says so with an empty project list and a reason, which is what a caller needs to decide whether
    /// to ask for a map or to build.
    /// </summary>
    SessionStatus Read(string root);
}
