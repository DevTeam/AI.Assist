using System;
using System.Collections.Generic;

namespace AI.Assist.Abstractions;

/// <summary>
/// Names and versions of the dependency injection facts a generator writes next to the code map.
/// A fact file describes a composition that a compile-time container generated: its setup, roots,
/// bindings, edges and diagnostics. The map of a project stays the description of the sources; this
/// file is the author's own statement about what the generator did, so the map can show it without
/// re-deriving it from Roslyn.
/// The constants sit on the contract rather than on a static class, the same way as
/// <see cref="IMapSchema"/> and <see cref="IMapRoles"/>.
/// </summary>
public interface IDiFactsSchema
{
    /// <summary>Changing a record field or an ordering rule here is a schema change.</summary>
    public const int SchemaVersion = 1;

    /// <summary>The file name a generator writes into its facts directory.</summary>
    public const string FileName = "di.ndjson";

    /// <summary>The directory of the snapshot that holds the facts of every project.</summary>
    public const string Directory = "di";

    /// <summary>The generator this format was agreed with; a reader refuses a file that names another generator.</summary>
    public const string Generator = "Pure.DI";

    /// <summary>
    /// The MSBuild property that publishes where this file belongs. A source generator of a container
    /// package cannot read a value of MSBuild and does not know the intermediate directory of a
    /// project, so the map publishes the path and passes it to the compiler as an analyzer config
    /// property; a generator then reads <c>build_property.ai_assistfactspath</c> (Roslyn lowercases a
    /// property name) and writes exactly there. The property is set whenever the map is on, whether or
    /// not the project also uses the generator of this package.
    /// </summary>
    public const string FactsPathProperty = "AI_AssistFactsPath";

    public const string MetaKind = "meta";
    public const string SetupKind = "setup";
    public const string RootKind = "root";
    public const string BindingKind = "binding";
    public const string EdgeKind = "edge";
    public const string DiagnosticKind = "diagnostic";
}

/// <summary>
/// The first line of a facts file: what wrote it, which schema it follows and how the rest of the
/// file can be compared with the copy a snapshot holds.
/// </summary>
public sealed class DiMeta
{
    public string Kind { get; set; } = IDiFactsSchema.MetaKind;

    public int Schema { get; set; } = IDiFactsSchema.SchemaVersion;

    public string Generator { get; set; } = IDiFactsSchema.Generator;

    /// <summary>The version of the generator, so a reader can tell two writers apart.</summary>
    public string GeneratorVersion { get; set; } = string.Empty;

    /// <summary>The assembly the compositions belong to; a mismatch means the file describes another project.</summary>
    public string Assembly { get; set; } = string.Empty;

    /// <summary>SHA256 of the records of this file, computed by <see cref="IDiFactsWriter"/>.</summary>
    public string Fingerprint { get; set; } = string.Empty;

    /// <summary>The number of compositions the file describes.</summary>
    public int Setups { get; set; }
}

/// <summary>One composition of the project.</summary>
public sealed class DiSetup
{
    public string Kind { get; set; } = IDiFactsSchema.SetupKind;

    /// <summary>The full name of the composition type, for example <c>Sample.App.Composition</c>.</summary>
    public string Composition { get; set; } = string.Empty;
}

/// <summary>An entry point of a composition: the property or method through which a consumer asks for an instance.</summary>
public sealed class DiRoot
{
    public string Kind { get; set; } = IDiFactsSchema.RootKind;

    public string Composition { get; set; } = string.Empty;

    /// <summary>The name of the member; empty for an anonymous root.</summary>
    public string Name { get; set; } = string.Empty;

    public string Type { get; set; } = string.Empty;

    public bool IsPublic { get; set; }

    /// <summary>How many arguments the root method takes; zero for a property.</summary>
    public int Args { get; set; }
}

/// <summary>One binding of a composition: the contract a consumer asks for and what the container returns.</summary>
public sealed class DiBinding
{
    public string Kind { get; set; } = IDiFactsSchema.BindingKind;

    public string Composition { get; set; } = string.Empty;

    /// <summary>The identifier the generator assigned; unique within one composition run.</summary>
    public int Id { get; set; }

    public string[] Contracts { get; set; } = Array.Empty<string>();

    /// <summary>The tag a contract was bound with, or <c>null</c> for the untagged binding.</summary>
    public string? Tag { get; set; }

    /// <summary><c>Transient</c>, <c>Singleton</c>, <c>PerResolve</c>, <c>PerBlock</c> or <c>Scoped</c>.</summary>
    public string Lifetime { get; set; } = string.Empty;

    public string Implementation { get; set; } = string.Empty;

    /// <summary><c>constructor</c>, <c>factory</c>, <c>argument</c> or <c>implementation</c>.</summary>
    public string Source { get; set; } = string.Empty;
}

/// <summary>One dependency of one consumer: what is injected, into which member, and by what.</summary>
public sealed class DiEdge
{
    public string Kind { get; set; } = IDiFactsSchema.EdgeKind;

    public string Composition { get; set; } = string.Empty;

    /// <summary>The type that receives the injection.</summary>
    public string Consumer { get; set; } = string.Empty;

    /// <summary>The contract that is injected.</summary>
    public string Injection { get; set; } = string.Empty;

    public string? Tag { get; set; }

    /// <summary>The type the container supplies.</summary>
    public string Dependency { get; set; } = string.Empty;

    /// <summary>The position of the parameter or the constructor argument, when the generator reports one.</summary>
    public int? Position { get; set; }
}

/// <summary>A diagnostic the generator reported for a composition.</summary>
public sealed class DiDiagnostic
{
    public string Kind { get; set; } = IDiFactsSchema.DiagnosticKind;

    public string Composition { get; set; } = string.Empty;

    /// <summary>The identifier of the diagnostic, for example <c>DIE000</c>.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>The message as the generator produced it; it may be localized, so a reader relies on <see cref="Id"/>.</summary>
    public string Message { get; set; } = string.Empty;
}

/// <summary>
/// The facts of one project, as a writer builds them and as a reader receives them. The records are
/// kept as lists of their own kind, so a caller never has to unpack a union by hand.
/// </summary>
public sealed class DiFacts
{
    public string GeneratorVersion { get; set; } = string.Empty;

    public string Assembly { get; set; } = string.Empty;

    public List<DiSetup> Setups { get; } = new List<DiSetup>();

    public List<DiRoot> Roots { get; } = new List<DiRoot>();

    public List<DiBinding> Bindings { get; } = new List<DiBinding>();

    public List<DiEdge> Edges { get; } = new List<DiEdge>();

    public List<DiDiagnostic> Diagnostics { get; } = new List<DiDiagnostic>();

    /// <summary>True when there is nothing to describe: no composition, no record.</summary>
    public bool IsEmpty =>
        Setups.Count == 0
        && Roots.Count == 0
        && Bindings.Count == 0
        && Edges.Count == 0
        && Diagnostics.Count == 0;
}

/// <summary>
/// What a reader learned from a facts file. Three questions have three answers:
/// the file exists or not, it was written for this project and schema or not, and what it holds.
/// </summary>
public sealed class DiFactsReadResult
{
    private DiFactsReadResult(bool found, bool accepted, string reason, DiFacts facts, DiMeta meta)
    {
        Found = found;
        Accepted = accepted;
        Reason = reason;
        Facts = facts;
        Meta = meta;
    }

    /// <summary>False when there is no facts file at all; that is a normal state, not a problem.</summary>
    public bool Found { get; }

    /// <summary>False when the file exists but describes another schema, generator or project.</summary>
    public bool Accepted { get; }

    /// <summary>Why a found file was refused; empty when nothing was refused.</summary>
    public string Reason { get; }

    public DiFacts Facts { get; }

    /// <summary>
    /// The first line of the file. A snapshot keeps it next to the copy of the file, so a reader can
    /// compare the fingerprint of the facts the build wrote with the facts the snapshot holds.
    /// </summary>
    public DiMeta Meta { get; }

    /// <summary>The fingerprint of the records, or an empty string when there is no file.</summary>
    public string Fingerprint => Meta.Fingerprint;

    public static DiFactsReadResult Missing() =>
        new DiFactsReadResult(false, false, string.Empty, new DiFacts(), new DiMeta());

    public static DiFactsReadResult Refused(string reason) =>
        new DiFactsReadResult(true, false, reason, new DiFacts(), new DiMeta());

    public static DiFactsReadResult Of(DiFacts facts, DiMeta meta) =>
        new DiFactsReadResult(true, true, string.Empty, facts, meta);
}
