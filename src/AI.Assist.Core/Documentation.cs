using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.CodeAnalysis;

namespace AI.Assist.Core;

/// <summary>One named part of a documentation comment: a parameter, a type parameter or an exception.</summary>
public sealed class DocumentationMember
{
    public DocumentationMember(string name, string text)
    {
        Name = name;
        Text = text;
    }

    /// <summary>The name of a parameter or of a type parameter, or the type an exception names.</summary>
    public string Name { get; }

    public string Text { get; }
}

/// <summary>
/// A documentation comment reduced to what a reader of the map can use: what a declaration does, what
/// its parameters mean, what it returns and throws, and which declarations the text refers to. The XML
/// of a comment is markup written for a documentation viewer; a model needs the sentences and the
/// cross-references. The map has a single field for a description, so the pieces are rendered into one
/// line and the format itself does not change.
/// </summary>
public sealed class DocumentationInfo
{
    /// <summary>Upper bound of a rendered description, so one long comment cannot swamp the map.</summary>
    public const int MaxLength = 500;

    /// <summary>
    /// Upper bound of the first sentence of a description, which is what a listing shows: a map line and
    /// a record of an outline are one line each, and a full description would cost a page of them.
    /// </summary>
    public const int MaxSentence = 200;

    /// <summary>The text of <c>&lt;summary&gt;</c>: the one sentence that answers "what is this".</summary>
    public string Summary { get; set; } = string.Empty;

    /// <summary>The text of <c>&lt;returns&gt;</c>.</summary>
    public string Returns { get; set; } = string.Empty;

    /// <summary>The text of <c>&lt;value&gt;</c>, the description of a property value.</summary>
    public string Value { get; set; } = string.Empty;

    /// <summary>The text of <c>&lt;remarks&gt;</c>: the detail that does not belong in a summary.</summary>
    public string Remarks { get; set; } = string.Empty;

    /// <summary>The text of <c>&lt;example&gt;</c>: the usage a reader copies.</summary>
    public string Example { get; set; } = string.Empty;

    public List<DocumentationMember> Parameters { get; } = new List<DocumentationMember>();

    public List<DocumentationMember> TypeParameters { get; } = new List<DocumentationMember>();

    public List<DocumentationMember> Exceptions { get; } = new List<DocumentationMember>();

    /// <summary>Documentation ids the text refers to, in the order the text names them.</summary>
    public List<string> References { get; } = new List<string>();

    /// <summary>The cref of <c>&lt;inheritdoc cref="..."/&gt;</c>, or an empty string.</summary>
    public string InheritdocReference { get; set; } = string.Empty;

    /// <summary>True when the comment asks for the documentation of another declaration.</summary>
    public bool HasInheritdoc { get; set; }

    /// <summary>True when no part of the comment carries text.</summary>
    public bool IsEmpty =>
        Summary.Length == 0
        && Returns.Length == 0
        && Value.Length == 0
        && Remarks.Length == 0
        && Example.Length == 0
        && Parameters.Count == 0
        && TypeParameters.Count == 0
        && Exceptions.Count == 0;

    /// <summary>
    /// The description as the map stores it: the summary, then the parts a reader would otherwise have
    /// to open the file for, each labelled. A comment that carries only a summary renders as exactly
    /// that summary, so a short comment stays short.
    /// </summary>
    public string Render()
    {
        if (IsEmpty)
        {
            return string.Empty;
        }

        var parts = new List<string>();
        Add(parts, string.Empty, Summary);
        Add(parts, "Params: ", Describe(Parameters));
        Add(parts, "Type params: ", Describe(TypeParameters));
        Add(parts, "Returns: ", Returns);
        Add(parts, "Value: ", Value);
        Add(parts, "Throws: ", Describe(Exceptions));
        Add(parts, "Remarks: ", Remarks);
        Add(parts, "Example: ", Example);

        var text = string.Join(" ", parts);
        if (text.Length > MaxLength)
        {
            // A cut description is declared as a cut one: a reader must know that the text goes on.
            text = text.Substring(0, MaxLength - 3).TrimEnd() + "...";
        }

        return text;
    }

    /// <summary>
    /// Fills the parts this comment leaves out from the documentation it inherits and links to that
    /// declaration, so an override that only says <c>&lt;inheritdoc/&gt;</c> is not described as empty.
    /// </summary>
    public void Inherit(DocumentationInfo inherited, string inheritedId)
    {
        if (Summary.Length == 0)
        {
            Summary = inherited.Summary;
        }

        if (Returns.Length == 0)
        {
            Returns = inherited.Returns;
        }

        if (Value.Length == 0)
        {
            Value = inherited.Value;
        }

        if (Remarks.Length == 0)
        {
            Remarks = inherited.Remarks;
        }

        if (Example.Length == 0)
        {
            Example = inherited.Example;
        }

        if (Parameters.Count == 0)
        {
            Parameters.AddRange(inherited.Parameters);
        }

        if (TypeParameters.Count == 0)
        {
            TypeParameters.AddRange(inherited.TypeParameters);
        }

        if (Exceptions.Count == 0)
        {
            Exceptions.AddRange(inherited.Exceptions);
        }

        AddReference(inheritedId);
    }

    /// <summary>Adds a documentation id a reader may follow; a marking of an unresolved cref is skipped.</summary>
    public void AddReference(string? id)
    {
        if (string.IsNullOrEmpty(id) || id!.Length < 3 || id.IndexOf(':') < 0 || id[0] == '!')
        {
            return;
        }

        if (!References.Contains(id))
        {
            References.Add(id);
        }
    }

    private void Add(List<string> parts, string label, string text)
    {
        if (text.Length > 0)
        {
            parts.Add(label + text);
        }
    }

    private void Add(List<string> parts, string label, List<DocumentationMember> members)
    {
        var text = Describe(members);
        if (text.Length > 0)
        {
            parts.Add(label + text);
        }
    }

    /// <summary>The named parts of a comment as one phrase: <c>count — how many; name — what it is</c>.</summary>
    private string Describe(List<DocumentationMember> members)
    {
        var builder = new StringBuilder();
        foreach (var member in members)
        {
            if (builder.Length > 0)
            {
                builder.Append("; ");
            }

            builder.Append(member.Name).Append(" — ").Append(member.Text.Length == 0 ? "?" : member.Text);
        }

        return builder.ToString();
    }
}

/// <summary>
/// Reads the XML Roslyn produces for a documentation comment. The parser is deliberately small and
/// hand written: a source generator runs inside the compiler process, where an assembly the compiler
/// does not already have would fail to load, so the map may not depend on a library for this.
/// </summary>
public interface IXmlDocumentation
{
    DocumentationInfo Read(string? xml);

    /// <summary>The name a cref shows in prose: the simple name without generic arity or a parameter list.</summary>
    string DisplayName(string? id);

    /// <summary>
    /// The first sentence of a rendered description, cut at <see cref="DocumentationInfo.MaxSentence"/>
    /// and marked with <c>...</c> when it was cut. A listing shows this rather than the whole description:
    /// one sentence answers "what is this" and keeps one declaration on one line.
    /// </summary>
    string Sentence(string documentation);
}

/// <summary>The documentation parser of the map, shared by every consumer of a map.</summary>
public sealed class XmlDocumentation : IXmlDocumentation
{
    private readonly ISymbolEdges _symbolEdges;

    public XmlDocumentation(ISymbolEdges symbolEdges)
    {
        _symbolEdges = symbolEdges;
    }

    public DocumentationInfo Read(string? xml)
    {
        var result = new DocumentationInfo();
        if (string.IsNullOrEmpty(xml))
        {
            return result;
        }

        new Reader(xml!, result, this).Run();
        return result;
    }

    /// <summary>The name a cref shows in prose: the simple name without generic arity or a parameter list.</summary>
    public string DisplayName(string? id)
    {
        // Roslyn prefixes a cref it could not bind with '!'. Such a reference names nothing, and a
        // reader must not be shown a declaration that does not exist.
        if (string.IsNullOrEmpty(id) || id!.Length < 3 || id[0] == '!')
        {
            return string.Empty;
        }

        var name = _symbolEdges.SimpleNameOf(id!);
        var tick = name.IndexOf('`');
        return tick > 0 ? name.Substring(0, tick) : name;
    }

    public string Sentence(string documentation)
    {
        if (string.IsNullOrEmpty(documentation))
        {
            return string.Empty;
        }

        var end = documentation.IndexOf(". ", StringComparison.Ordinal);
        var sentence = end > 0 ? documentation.Substring(0, end + 1) : documentation;
        return sentence.Length <= DocumentationInfo.MaxSentence
            ? sentence
            : sentence.Substring(0, DocumentationInfo.MaxSentence - 3) + "...";
    }

    private sealed class Reader
    {
        private readonly string _xml;
        private readonly DocumentationInfo _documentation;
        private readonly IXmlDocumentation _owner;
        private readonly List<Frame> _frames = new List<Frame>();
        private int _position;

        public Reader(string xml, DocumentationInfo documentation, IXmlDocumentation owner)
        {
            _xml = xml;
            _documentation = documentation;
            _owner = owner;
        }

        public void Run()
        {
            while (_position < _xml.Length)
            {
                var current = _xml[_position];
                if (current == '<')
                {
                    Element();
                }
                else if (current == '&')
                {
                    Entity();
                }
                else
                {
                    Text(current);
                    _position++;
                }
            }

            // A comment may be cut in the editor. The text a section already carries is still true, so
            // the sections left open are completed instead of the whole comment being dropped.
            for (var i = _frames.Count - 1; i >= 0; i--)
            {
                _frames[i].Complete();
            }

            _frames.Clear();
        }

        /// <summary>Reads a tag: a section, an inline reference, a container or a comment.</summary>
        private void Element()
        {
            var end = EndOfTag();
            if (end < 0)
            {
                _position = _xml.Length;
                return;
            }

            var body = _xml.Substring(_position + 1, end - _position - 1);
            _position = end + 1;

            if (body.StartsWith("!--", StringComparison.Ordinal))
            {
                var close = _xml.IndexOf("-->", _position, StringComparison.Ordinal);
                _position = close < 0 ? _xml.Length : close + 3;
                return;
            }

            if (body.StartsWith("?", StringComparison.Ordinal) || body.StartsWith("!", StringComparison.Ordinal))
            {
                return;
            }

            if (body.StartsWith("/", StringComparison.Ordinal))
            {
                Close(Lower(body.Substring(1).Trim()));
                return;
            }

            var selfClosing = body.EndsWith("/", StringComparison.Ordinal);
            if (selfClosing)
            {
                body = body.Substring(0, body.Length - 1);
            }

            string name;
            var attributes = Attributes(body, out name);
            var lower = Lower(name);

            if (lower == "see" || lower == "seealso")
            {
                _documentation.AddReference(Value(attributes, "cref"));
            }
            else if (lower == "inheritdoc")
            {
                _documentation.HasInheritdoc = true;
                var reference = Value(attributes, "cref");
                if (!string.IsNullOrEmpty(reference))
                {
                    _documentation.InheritdocReference = reference!;
                    _documentation.AddReference(reference);
                }
            }

            if (selfClosing)
            {
                Inline(lower, attributes);
                return;
            }

            Open(lower, attributes);
        }

        /// <summary>The text a self-closing tag contributes to the section it sits in.</summary>
        private void Inline(string name, Dictionary<string, string> attributes)
        {
            switch (name)
            {
                case "see":
                case "seealso":
                    var cref = Value(attributes, "cref");
                    if (!string.IsNullOrEmpty(cref))
                    {
                        Text(_owner.DisplayName(cref));
                        return;
                    }

                    var langword = Value(attributes, "langword");
                    if (!string.IsNullOrEmpty(langword))
                    {
                        Text(langword!);
                        return;
                    }

                    var href = Value(attributes, "href");
                    if (!string.IsNullOrEmpty(href))
                    {
                        Text(href!);
                    }

                    return;
                case "paramref":
                case "typeparamref":
                    var parameter = Value(attributes, "name");
                    if (!string.IsNullOrEmpty(parameter))
                    {
                        Text(parameter!);
                    }

                    return;
            }
        }

        private void Open(string name, Dictionary<string, string> attributes)
        {
            switch (name)
            {
                case "summary":
                    Push(name, text => _documentation.Summary = text);
                    return;
                case "remarks":
                    Push(name, text => _documentation.Remarks = text);
                    return;
                case "returns":
                    Push(name, text => _documentation.Returns = text);
                    return;
                case "value":
                    Push(name, text => _documentation.Value = text);
                    return;
                case "example":
                    Push(name, text => _documentation.Example = text);
                    return;
                case "param":
                    Push(name, Callback(_documentation.Parameters, Value(attributes, "name")));
                    return;
                case "typeparam":
                    Push(name, Callback(_documentation.TypeParameters, Value(attributes, "name")));
                    return;
                case "exception":
                    var type = Value(attributes, "cref");
                    _documentation.AddReference(type);
                    Push(name, Callback(_documentation.Exceptions, _owner.DisplayName(type)));
                    return;
            }

            // Any other element — a paragraph, a list, a code sample, an inline reference with a body —
            // is a container: its text belongs to the section it sits in.
            _frames.Add(new Frame(name, null, null, Normalize));
        }

        private Action<string> Callback(List<DocumentationMember> members, string? name) =>
            text => members.Add(new DocumentationMember(string.IsNullOrEmpty(name) ? "?" : name!, text));

        private void Push(string name, Action<string> set) =>
            _frames.Add(new Frame(name, new StringBuilder(), set, Normalize));

        private void Close(string name)
        {
            for (var i = _frames.Count - 1; i >= 0; i--)
            {
                if (!string.Equals(_frames[i].Name, name, StringComparison.Ordinal))
                {
                    continue;
                }

                for (var j = _frames.Count - 1; j >= i; j--)
                {
                    var frame = _frames[j];
                    _frames.RemoveAt(j);
                    frame.Complete();
                }

                return;
            }
        }

        /// <summary>Appends a character to the text of the innermost section, if any.</summary>
        private void Text(char value)
        {
            for (var i = _frames.Count - 1; i >= 0; i--)
            {
                var text = _frames[i].Text;
                if (text != null)
                {
                    text.Append(value);
                    return;
                }
            }
        }

        private void Text(string value)
        {
            foreach (var symbol in value)
            {
                Text(symbol);
            }
        }

        private void Entity()
        {
            var limit = Math.Min(_xml.Length - 1, _position + 12);
            var semicolon = -1;
            for (var i = _position + 1; i <= limit; i++)
            {
                if (_xml[i] == ';')
                {
                    semicolon = i;
                    break;
                }
            }

            if (semicolon < 0)
            {
                Text('&');
                _position++;
                return;
            }

            var name = _xml.Substring(_position + 1, semicolon - _position - 1);
            var decoded = Decode(name);
            if (decoded == null)
            {
                Text('&');
                _position++;
                return;
            }

            Text(decoded);
            _position = semicolon + 1;
        }

        private int EndOfTag()
        {
            var quote = '\0';
            for (var i = _position + 1; i < _xml.Length; i++)
            {
                var current = _xml[i];
                if (quote != '\0')
                {
                    if (current == quote)
                    {
                        quote = '\0';
                    }

                    continue;
                }

                if (current == '"' || current == '\'')
                {
                    quote = current;
                    continue;
                }

                if (current == '>')
                {
                    return i;
                }
            }

            return -1;
        }

        private sealed class Frame
        {
            private readonly StringBuilder? _text;
            private readonly Action<string>? _set;
            private readonly Func<string, string> _normalize;

            public Frame(string name, StringBuilder? text, Action<string>? set, Func<string, string> normalize)
            {
                Name = name;
                _text = text;
                _set = set;
                _normalize = normalize;
            }

            public string Name { get; }

            public StringBuilder? Text => _text;

            /// <summary>Hands the normalized text of a section over when the section closes.</summary>
            public void Complete()
            {
                if (_text == null || _set == null)
                {
                    return;
                }

                _set(_normalize(_text.ToString()));
            }
        }

        private string Lower(string value) => value.ToLowerInvariant();

        private Dictionary<string, string> Attributes(string body, out string name)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            var position = 0;
            while (position < body.Length && !char.IsWhiteSpace(body[position]) && body[position] != '/')
            {
                position++;
            }

            name = body.Substring(0, position);
            while (position < body.Length)
            {
                while (position < body.Length && char.IsWhiteSpace(body[position]))
                {
                    position++;
                }

                if (position >= body.Length)
                {
                    break;
                }

                var start = position;
                while (position < body.Length && !char.IsWhiteSpace(body[position]) && body[position] != '=')
                {
                    position++;
                }

                var key = Lower(body.Substring(start, position - start));
                while (position < body.Length && char.IsWhiteSpace(body[position]))
                {
                    position++;
                }

                if (position < body.Length && body[position] == '=')
                {
                    position++;
                    while (position < body.Length && char.IsWhiteSpace(body[position]))
                    {
                        position++;
                    }

                    if (position < body.Length && (body[position] == '"' || body[position] == '\''))
                    {
                        var quote = body[position];
                        position++;
                        var valueStart = position;
                        while (position < body.Length && body[position] != quote)
                        {
                            position++;
                        }

                        var value = body.Substring(valueStart, position - valueStart);
                        position++;
                        result[key] = DecodeText(value);
                        continue;
                    }
                }

                if (key.Length > 0)
                {
                    result[key] = string.Empty;
                }
            }

            return result;
        }

        private string? Value(Dictionary<string, string> attributes, string name)
        {
            string value;
            return attributes.TryGetValue(name, out value) ? value : null;
        }

        /// <summary>Decodes the entities of an attribute value or a text run; <c>null</c> means "not an entity".</summary>
        private string? Decode(string name)
        {
            switch (name)
            {
                case "amp":
                    return "&";
                case "lt":
                    return "<";
                case "gt":
                    return ">";
                case "quot":
                    return "\"";
                case "apos":
                    return "'";
                case "nbsp":
                    return " ";
            }

            if (name.Length > 1 && name[0] == '#')
            {
                int code;
                var digits = name.Substring(1);
                var parsed = digits.StartsWith("x", StringComparison.OrdinalIgnoreCase)
                    ? int.TryParse(digits.Substring(1), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out code)
                    : int.TryParse(digits, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out code);

                if (parsed && code > 0 && code <= 0x10FFFF)
                {
                    return char.ConvertFromUtf32(code);
                }
            }

            return null;
        }

        private string DecodeText(string value)
        {
            if (value.IndexOf('&') < 0)
            {
                return value;
            }

            var builder = new StringBuilder(value.Length);
            for (var i = 0; i < value.Length; i++)
            {
                if (value[i] != '&')
                {
                    builder.Append(value[i]);
                    continue;
                }

                var semicolon = value.IndexOf(';', i + 1);
                if (semicolon < 0 || semicolon - i > 12)
                {
                    builder.Append('&');
                    continue;
                }

                var decoded = Decode(value.Substring(i + 1, semicolon - i - 1));
                if (decoded == null)
                {
                    builder.Append('&');
                    continue;
                }

                builder.Append(decoded);
                i = semicolon;
            }

            return builder.ToString();
        }

        /// <summary>Collapses the whitespace of a comment, whose line breaks carry no meaning.</summary>
        private string Normalize(string text)
        {
            var builder = new StringBuilder(text.Length);
            var space = false;
            foreach (var symbol in text)
            {
                if (char.IsWhiteSpace(symbol))
                {
                    space = builder.Length > 0;
                    continue;
                }

                if (space)
                {
                    builder.Append(' ');
                    space = false;
                }

                builder.Append(symbol);
            }

            return builder.ToString();
        }
    }
}

/// <summary>
/// Reads the documentation of a declaration, following <c>&lt;inheritdoc/&gt;</c> to the declaration
/// the comment refers to. Roslyn leaves that tag unresolved: an override that says only
/// <c>&lt;inheritdoc/&gt;</c> would otherwise be described as undocumented.
/// </summary>
public interface IDocumentationReader
{
    DocumentationInfo Read(ISymbol symbol, Compilation compilation, System.Threading.CancellationToken cancellationToken);
}

/// <summary>The reader follows an <c>inheritdoc</c> chain with the parser of the map.</summary>
public sealed class DocumentationReader : IDocumentationReader
{
    /// <summary>How many declarations an <c>inheritdoc</c> chain may cross before it is left alone.</summary>
    private const int MaxDepth = 8;

    private readonly IXmlDocumentation _xmlDocumentation;

    public DocumentationReader(IXmlDocumentation xmlDocumentation)
    {
        _xmlDocumentation = xmlDocumentation;
    }

    public DocumentationInfo Read(ISymbol symbol, Compilation compilation, System.Threading.CancellationToken cancellationToken) =>
        Read(symbol, compilation, 0, new List<ISymbol>(), cancellationToken);

    private DocumentationInfo Read(
        ISymbol symbol,
        Compilation compilation,
        int depth,
        List<ISymbol> visited,
        System.Threading.CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var documentation = _xmlDocumentation.Read(symbol.GetDocumentationCommentXml(expandIncludes: false, cancellationToken: cancellationToken));
        if (!documentation.HasInheritdoc || depth >= MaxDepth)
        {
            return documentation;
        }

        var target = Target(symbol, documentation, compilation);
        if (target == null || Contains(visited, target))
        {
            return documentation;
        }

        var id = Microsoft.CodeAnalysis.DocumentationCommentId.CreateDeclarationId(target) ?? string.Empty;
        visited.Add(symbol);
        documentation.Inherit(Read(target, compilation, depth + 1, visited, cancellationToken), id);
        return documentation;
    }

    /// <summary>The declaration whose documentation a comment inherits.</summary>
    private ISymbol? Target(ISymbol symbol, DocumentationInfo documentation, Compilation compilation)
    {
        if (documentation.InheritdocReference.Length > 0)
        {
            var explicitTarget = Microsoft.CodeAnalysis.DocumentationCommentId
                .GetFirstSymbolForDeclarationId(documentation.InheritdocReference, compilation);
            if (explicitTarget != null)
            {
                return explicitTarget;
            }
        }

        switch (symbol)
        {
            case IMethodSymbol method:
                if (method.OverriddenMethod != null)
                {
                    return method.OverriddenMethod;
                }

                if (method.ExplicitInterfaceImplementations.Length > 0)
                {
                    return method.ExplicitInterfaceImplementations[0];
                }

                break;
            case IPropertySymbol property:
                if (property.OverriddenProperty != null)
                {
                    return property.OverriddenProperty;
                }

                if (property.ExplicitInterfaceImplementations.Length > 0)
                {
                    return property.ExplicitInterfaceImplementations[0];
                }

                break;
            case IEventSymbol @event:
                if (@event.OverriddenEvent != null)
                {
                    return @event.OverriddenEvent;
                }

                break;
            case INamedTypeSymbol type:
                return type.BaseType;
        }

        return InterfaceMember(symbol);
    }

    /// <summary>The interface member a declaration implements, the other source of an inherited summary.</summary>
    private ISymbol? InterfaceMember(ISymbol symbol)
    {
        var type = symbol.ContainingType;
        if (type == null)
        {
            return null;
        }

        foreach (var contract in type.AllInterfaces)
        {
            foreach (var member in contract.GetMembers(symbol.Name))
            {
                if (SymbolEqualityComparer.Default.Equals(type.FindImplementationForInterfaceMember(member), symbol))
                {
                    return member;
                }
            }
        }

        return null;
    }

    private bool Contains(List<ISymbol> symbols, ISymbol symbol)
    {
        foreach (var candidate in symbols)
        {
            if (SymbolEqualityComparer.Default.Equals(candidate, symbol))
            {
                return true;
            }
        }

        return false;
    }
}
