using System.Collections.Generic;

namespace AI.Assist.Mcp;

/// <summary>
/// What a build of one project says about how its code is compiled: the sources, the references, the
/// language and the symbols. It is the input of a compilation and nothing else, so a caller that holds
/// it needs no loaded workspace, no solution and no probe of its own.
/// </summary>
public sealed class ProjectQueryResult
{
    public string NoWarn { get; set; } = string.Empty;
    public string Nullable { get; set; } = string.Empty;

    /// <summary>The assembly name, which is what a reference to this project is named by.</summary>
    public string AssemblyName { get; set; } = string.Empty;

    /// <summary>Absolute path of the project file the answer describes.</summary>
    public string ProjectPath { get; set; } = string.Empty;

    public string TargetFramework { get; set; } = string.Empty;

    public string LangVersion { get; set; } = "latest";

    public string OutputType { get; set; } = "Library";

    /// <summary>Absolute path of the intermediate directory, whose files a reader never wants.</summary>
    public string IntermediateDirectory { get; set; } = string.Empty;

    /// <summary>The preprocessor symbols the compiler is given, in their declared order.</summary>
    public List<string> DefineConstants { get; } = new List<string>();

    /// <summary>Absolute paths of the files that take part in the compilation.</summary>
    public List<string> CompileFiles { get; } = new List<string>();

    /// <summary>The resolved references of the project, in the order the build reported them.</summary>
    public List<ReferenceItem> References { get; } = new List<ReferenceItem>();

    /// <summary>
    /// Why the query produced nothing usable, or an empty string. A caller reports this instead of
    /// failing: a session that cannot compile one project still answers about the rest.
    /// </summary>
    public string Error { get; set; } = string.Empty;

    public bool Succeeded => Error.Length == 0 && CompileFiles.Count > 0;
}

/// <summary>
/// One reference of a project. A reference that points at another project of the same repository keeps
/// the project file, so a session can replace it with the compilation it holds instead of trusting an
/// assembly file that another build may have left behind.
/// </summary>
public sealed class ReferenceItem
{
    public ReferenceItem(string path, string projectFile)
    {
        Path = path;
        ProjectFile = projectFile;
    }

    /// <summary>Absolute path of the reference assembly.</summary>
    public string Path { get; }

    /// <summary>
    /// Absolute path of the project this reference came from, or an empty string when the reference is
    /// an assembly and not a project of the repository.
    /// </summary>
    public string ProjectFile { get; }
}
