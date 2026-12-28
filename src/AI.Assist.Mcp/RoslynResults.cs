using System;

namespace AI.Assist.Mcp;

/// <summary>
/// What the compiler bound a position of a file to: the member overload resolution chose, the
/// candidates it refused, the alias the name stands for and the constant it folds to.
/// </summary>
/// <remarks>
/// The answer exists beside <c>symbol_at</c> and not instead of it. <c>symbol_at</c> names the
/// declaration a caret sits in, which a reader wants when it asks "what am I editing"; this answer
/// names what a name or a call means, which a reader wants when it asks "which overload is this".
/// No text search answers the second question and no map can: the map holds declarations, not the
/// binding the compiler made of one use of one.
/// </remarks>
public sealed class ResolveResult : IAnswered
{
    public string Root { get; set; } = string.Empty;

    public string Tier { get; set; } = SessionTiers.Compilation;

    public string Reason { get; set; } = string.Empty;

    public int Generation { get; set; }

    public bool Stale { get; set; }

    /// <summary>The file the question named, relative to the root of the session.</summary>
    public string File { get; set; } = string.Empty;

    /// <summary>1-based <c>line:column</c> the question pointed at, or an empty string.</summary>
    public string At { get; set; } = string.Empty;

    /// <summary>The text of the line, trimmed, so a reader sees the question without opening the file.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>
    /// The syntax the position resolved at, such as <c>InvocationExpression</c>. A caller sees which
    /// node was asked about instead of guessing what the tool picked under the caret.
    /// </summary>
    public string Node { get; set; } = string.Empty;

    /// <summary>The symbol the node binds to, or <c>null</c> when nothing binds.</summary>
    public SymbolInfo? Symbol { get; set; }

    /// <summary>
    /// The candidates overload resolution refused, with their signatures. An ambiguous call names all
    /// of them here rather than reporting one symbol the compiler never chose.
    /// </summary>
    public SymbolInfo[] Candidates { get; set; } = Array.Empty<SymbolInfo>();

    /// <summary>
    /// Why no single symbol binds while candidates exist: <c>ambiguous</c>, <c>notFound</c>,
    /// <c>overloadResolutionFailure</c> or an empty string when the answer carries a symbol.
    /// </summary>
    public string CandidateReason { get; set; } = string.Empty;

    /// <summary>The full name an identifier is an alias of, or an empty string for anything else.</summary>
    public string Alias { get; set; } = string.Empty;

    /// <summary>True when the expression is a compile-time constant, so <see cref="Constant"/> means something.</summary>
    public bool HasConstant { get; set; }

    /// <summary>The constant value in the invariant culture, or an empty string.</summary>
    public string Constant { get; set; } = string.Empty;
}

/// <summary>
/// The problems the compiler finds in one file, counted over the text a caller supplied rather than
/// over the text on disk.
/// </summary>/// <remarks>
/// A caller checks an edit it has not written yet: the text arrives as a parameter, the session
/// substitutes it into the tree it holds and reports what the compiler says about it. Nothing is
/// written, and the answer carries the same diagnostic shape as <c>diagnostics</c>, so a caller
/// compares it with the answer it would get after the write.
/// </remarks>
public sealed class CheckResult : IAnswered
{
    public string Root { get; set; } = string.Empty;

    public string Tier { get; set; } = SessionTiers.Compilation;

    public string Reason { get; set; } = string.Empty;

    public int Generation { get; set; }

    public bool Stale { get; set; }

    /// <summary>The file the answer describes, relative to the root of the session.</summary>
    public string File { get; set; } = string.Empty;

    /// <summary>
    /// <c>text</c> when the answer describes the text a caller sent, <c>file</c> when it describes the
    /// file as it is on disk. A reader has to know which of the two it is looking at.
    /// </summary>
    public string Checked { get; set; } = string.Empty;

    public DiagnosticItem[] Introduced { get; set; } = [];
    public DiagnosticItem[] Resolved { get; set; } = [];

    public DiagnosticItem[] Diagnostics { get; set; } = Array.Empty<DiagnosticItem>();

    /// <summary>The number of problems in the whole answer, which is what a caller acts on.</summary>
    public int Count => Diagnostics.Length;

    /// <summary>The number of them that are errors; a file with none compiles.</summary>
    public int Errors { get; set; }
}

/// <summary>
/// The type of an expression and the conversion the compiler applies to it: what <c>var</c> stands
/// for, what a lambda became and which implicit conversion an argument went through.
/// </summary>
/// <remarks>
/// A signature spells a declared type and never an inferred one. A caller that reads
/// <c>var result = service.Load();</c> cannot tell from the text what it holds, and the map has no
/// body to consult, so the question is answered from the semantic model of the compilation.
/// </remarks>
public sealed class TypeResult : IAnswered
{
    public string Root { get; set; } = string.Empty;

    public string Tier { get; set; } = SessionTiers.Compilation;

    public string Reason { get; set; } = string.Empty;

    public int Generation { get; set; }

    public bool Stale { get; set; }

    public string File { get; set; } = string.Empty;

    /// <summary>1-based <c>line:column</c> of the position, or an empty string.</summary>
    public string At { get; set; } = string.Empty;

    /// <summary>The text of the line, trimmed.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>The syntax of the expression the answer describes.</summary>
    public string Expression { get; set; } = string.Empty;

    /// <summary>The type of the expression as the compiler computed it, or an empty string.</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>The documentation id of the type, or an empty string for a type that has no declaration.</summary>
    public string TypeId { get; set; } = string.Empty;

    /// <summary>class, struct, interface, enum, delegate, array or typeparameter, in lower case.</summary>
    public string TypeKind { get; set; } = string.Empty;

    /// <summary>The type the context converts the expression to, or an empty string.</summary>
    public string ConvertedType { get; set; } = string.Empty;

    /// <summary>The conversion the compiler applies, such as <c>Identity</c> or <c>ImplicitReference</c>.</summary>
    public string Conversion { get; set; } = string.Empty;

    /// <summary>True when the context converts the expression to a type of its own.</summary>
    public bool Converted { get; set; }

    /// <summary>True when the type is a tuple, which a reader has to know to spell its members.</summary>
    public bool IsTuple { get; set; }

    /// <summary>
    /// The file that declares the type when this repository declares it, relative to the root of the
    /// session, so a caller goes from an expression to the source of its type in one call.
    /// </summary>
    public string DeclaredIn { get; set; } = string.Empty;

    /// <summary>The span of the declaration of the type, or an empty string for a type outside the repository.</summary>
    public string DeclaredAt { get; set; } = string.Empty;
}

/// <summary>One member of a type, in the shape of the map and across every file of a partial type.</summary>
public sealed class MemberEntry
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>method, constructor, property, field, event, class or another kind of the map.</summary>
    public string Kind { get; set; } = string.Empty;

    public string Signature { get; set; } = string.Empty;

    public string Accessibility { get; set; } = string.Empty;

    /// <summary>The file of this declaration, relative to the root of the session.</summary>
    public string File { get; set; } = string.Empty;

    /// <summary>1-based <c>line:column-line:column</c> of the declaration.</summary>
    public string Span { get; set; } = string.Empty;

    public bool IsStatic { get; set; }

    public bool IsAbstract { get; set; }

    public bool IsVirtual { get; set; }

    public bool IsOverride { get; set; }

    public bool IsObsolete { get; set; }

    /// <summary>The first sentence of the comment, or an empty string.</summary>
    public string Documentation { get; set; } = string.Empty;
}

/// <summary>
/// The members a type declares, over every file of a partial type and every part of a generic one.
/// </summary>
/// <remarks>
/// <c>outline</c> lists one file, so a type spread over three files has no single answer there. This
/// answer is about the type: a reader that asks "what does this class have" gets the members of the
/// whole declaration, with the file of each.
/// </remarks>
public sealed class MembersResult : IPagedResult, IAnswered
{
    public string Root { get; set; } = string.Empty;

    public string Tier { get; set; } = SessionTiers.Compilation;

    public string Reason { get; set; } = string.Empty;

    public int Generation { get; set; }

    public bool Stale { get; set; }

    /// <summary>The declaration the answer is about.</summary>
    public string Id { get; set; } = string.Empty;

    public string Signature { get; set; } = string.Empty;

    public string Kind { get; set; } = string.Empty;

    /// <summary>Every file that holds a part of the type, relative to the root of the session.</summary>
    public string[] Files { get; set; } = Array.Empty<string>();

    public MemberEntry[] Members { get; set; } = Array.Empty<MemberEntry>();

    /// <summary>The number of members of the whole type, which may exceed the ones the answer holds.</summary>
    public int Count { get; set; }

    public bool Truncated { get; set; }

    /// <summary>What cut the answer: the limit of records or the budget of characters.</summary>
    public string CutBy { get; set; } = string.Empty;

    public string? NextCursor { get; set; }
}

/// <summary>One variable of a region of code, as the analysis of the compiler reports it.</summary>
public sealed class VariableEntry
{
    public string Name { get; set; } = string.Empty;

    /// <summary>The type of the variable, as the compiler spells it.</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>Which way the region moves the value: <c>read</c>, <c>write</c>, both or <c>none</c>.</summary>
    public string Use { get; set; } = string.Empty;

    /// <summary>True when the region writes the variable on every path through it.</summary>
    public bool AlwaysWritten { get; set; }

    /// <summary>True when the region reads the variable before it writes it, so the old value matters.</summary>
    public bool ReadBeforeWrite { get; set; }
}

/// <summary>
/// What a region of one method reads, writes and captures, and how it leaves the flow.
/// </summary>
/// <remarks>
/// The question "what does this method change" is not an edge between declarations and not a span:
/// the map holds neither, and no text search separates a read from a write. The answer comes from the
/// data-flow analysis of the compiler, over the statements a caller names.
/// </remarks>
public sealed class DataFlowResult : IAnswered
{
    public string Code { get; set; } = string.Empty;
    public string NextAction { get; set; } = string.Empty;

    public string Root { get; set; } = string.Empty;

    public string Tier { get; set; } = SessionTiers.Compilation;

    public string Reason { get; set; } = string.Empty;

    public int Generation { get; set; }

    public bool Stale { get; set; }

    public string File { get; set; } = string.Empty;

    /// <summary>1-based <c>line:column-line:column</c> of the region that was analyzed.</summary>
    public string Region { get; set; } = string.Empty;

    /// <summary>The member the region sits in, by documentation id, or an empty string.</summary>
    public string Member { get; set; } = string.Empty;

    public string MemberSignature { get; set; } = string.Empty;

    /// <summary>The variables the region reads, writes or both.</summary>
    public VariableEntry[] Variables { get; set; } = Array.Empty<VariableEntry>();

    /// <summary>The declarations of fields and variables the region captures from outside itself.</summary>
    public string[] Captured { get; set; } = Array.Empty<string>();

    /// <summary>The values the region returns, as the compiler spells their types.</summary>
    public string[] Returns { get; set; } = Array.Empty<string>();

    /// <summary>True when every path through the region returns.</summary>
    public bool ReturnsOnAllPaths { get; set; }

    /// <summary>True when the region cannot be reached after the preceding code.</summary>
    public bool Unreachable { get; set; }

    /// <summary>True when the region can leave by an exception of its own.</summary>
    public bool Throws { get; set; }
}

/// <summary>One using directive of a file.</summary>
public sealed class UsingEntry
{
    /// <summary>The namespace, the type of a static import, or the alias target.</summary>
    public string Namespace { get; set; } = string.Empty;

    /// <summary>The alias the directive introduces, or an empty string for a plain import.</summary>
    public string Alias { get; set; } = string.Empty;

    /// <summary>True for <c>using static</c>.</summary>
    public bool IsStatic { get; set; }

    /// <summary>True when the directive carries <c>global</c>.</summary>
    public bool IsGlobal { get; set; }

    /// <summary>1-based <c>line:column-line:column</c> of the directive.</summary>
    public string Span { get; set; } = string.Empty;
}

/// <summary>A namespace that declares a type of the name an unresolved reference wanted.</summary>
public sealed class UsingCandidate
{
    public string Namespace { get; set; } = string.Empty;

    /// <summary>The type that would make the name bind, as the map spells a signature.</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>
    /// True when the compiler accepted the name once this namespace was imported: the tool proved the
    /// suggestion instead of guessing it from a name that merely matches.
    /// </summary>
    public bool Resolves { get; set; }
}

/// <summary>A name the compiler could not bind, with the namespaces that declare it.</summary>
public sealed class UnresolvedName
{
    /// <summary>The name written in the file.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The rule that reported it, <c>CS0246</c> or <c>CS0103</c>.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>1-based <c>line:column-line:column</c> of the name, or an empty string.</summary>
    public string Span { get; set; } = string.Empty;

    /// <summary>The text of the line, trimmed.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>
    /// The namespaces that declare a type of this name, those the compiler accepted first. An empty list
    /// means the name is declared nowhere the compilation references, so a using cannot fix it.
    /// </summary>
    public UsingCandidate[] Candidates { get; set; } = Array.Empty<UsingCandidate>();
}

/// <summary>
/// The using directives of one file: those it declares, those it does not need, and the names it uses
/// without importing the namespace that declares them.
/// </summary>
/// <remarks>
/// The list of a file is syntax and answers nothing about the rest of the project; the two other parts
/// are compiler diagnostics and a search of the referenced assemblies. A suggestion of a namespace is
/// either proven — the compiler stops reporting the name once the import is added — or reported without
/// the proof, and <see cref="UsingCandidate.Resolves"/> says which of the two it is.
/// </remarks>
public sealed class UsingsResult : IAnswered
{
    public string Root { get; set; } = string.Empty;

    public string Tier { get; set; } = SessionTiers.Compilation;

    public string Reason { get; set; } = string.Empty;

    public int Generation { get; set; }

    public bool Stale { get; set; }

    public string File { get; set; } = string.Empty;

    public UsingEntry[] Declared { get; set; } = Array.Empty<UsingEntry>();

    /// <summary>The directives the compiler reports as unnecessary, with their spans.</summary>
    public UsingEntry[] Unnecessary { get; set; } = Array.Empty<UsingEntry>();

    public UnresolvedName[] Unresolved { get; set; } = Array.Empty<UnresolvedName>();
}

/// <summary>One call from the code of a member to another member.</summary>
public sealed class CallEntry
{
    /// <summary>The member the call is written in, by documentation id.</summary>
    public string Caller { get; set; } = string.Empty;

    public string CallerSignature { get; set; } = string.Empty;

    /// <summary>The member the call reaches, by documentation id.</summary>
    public string Callee { get; set; } = string.Empty;

    public string CalleeSignature { get; set; } = string.Empty;

    /// <summary>The file of the call, relative to the root of the session, or an empty string.</summary>
    public string File { get; set; } = string.Empty;

    /// <summary>1-based <c>line:column-line:column</c> of the call syntax.</summary>
    public string Span { get; set; } = string.Empty;

    /// <summary>How many edges it takes to reach this call from the member the question named.</summary>
    public int Depth { get; set; }

    /// <summary>
    /// True when the callee belongs to this repository. A call into a framework or a package is a real
    /// call and is reported, but it is the end of what a session can follow.
    /// </summary>
    public bool IsLocal { get; set; }
}

/// <summary>
/// The calls a member makes, followed to a depth a caller chooses.
/// </summary>
/// <remarks>
/// <c>find_references</c> answers who names a declaration; this answers what a declaration reaches. The
/// two are different directions of the same graph, and neither is derivable from the other without
/// reading the bodies, which a map never holds.
/// </remarks>
public sealed class CallGraphResult : IAnswered
{
    public string Root { get; set; } = string.Empty;

    public string Tier { get; set; } = SessionTiers.Compilation;

    public string Reason { get; set; } = string.Empty;

    public int Generation { get; set; }

    public bool Stale { get; set; }

    public string Id { get; set; } = string.Empty;

    public string Signature { get; set; } = string.Empty;

    /// <summary>The members reached, nearest first and then in ordinal order of their documentation id.</summary>
    public CallEntry[] Calls { get; set; } = Array.Empty<CallEntry>();

    /// <summary>The distinct callees, which is what a caller checks before changing one of them.</summary>
    public int Count { get; set; }

    /// <summary>The depth the answer was followed to, as the command line decided or the caller asked.</summary>
    public int Depth { get; set; }

    /// <summary>True when the walk stopped at the depth bound while more calls existed.</summary>
    public bool Truncated { get; set; }
}

/// <summary>One declaration that implements or overrides another one.</summary>
public sealed class OverrideEntry
{
    public string Id { get; set; } = string.Empty;

    public string Signature { get; set; } = string.Empty;

    public string Kind { get; set; } = string.Empty;

    public string File { get; set; } = string.Empty;

    public string Span { get; set; } = string.Empty;

    /// <summary>
    /// How the two declarations relate: <c>implements</c> for a member of a type that implements an
    /// interface, <c>overrides</c> for a member that overrides a base one, and <c>implementedBy</c> or
    /// <c>overriddenBy</c> when the question named the other end of the same relation.
    /// </summary>
    public string Relation { get; set; } = string.Empty;
}

/// <summary>
/// What implements and what overrides one declaration, taken from the symbol table of the compilation.
/// </summary>
/// <remarks>
/// <c>type_hierarchy</c> describes a family of types; this describes one member. The question "what do I
/// have to implement" and its reverse "who implements this" are answered by the compiler's own mapping
/// and not by a comparison of names, which cannot tell two overloads apart.
/// </remarks>
public sealed class OverridesResult : IAnswered
{
    public string Root { get; set; } = string.Empty;

    public string Tier { get; set; } = SessionTiers.Compilation;

    public string Reason { get; set; } = string.Empty;

    public int Generation { get; set; }

    public bool Stale { get; set; }

    public string Id { get; set; } = string.Empty;

    public string Signature { get; set; } = string.Empty;

    public string Kind { get; set; } = string.Empty;

    /// <summary>True for an interface member, whose implementations are what a reader looks for.</summary>
    public bool IsAbstractOrInterface { get; set; }

    public OverrideEntry[] Entries { get; set; } = Array.Empty<OverrideEntry>();

    public int Count => Entries.Length;
}
