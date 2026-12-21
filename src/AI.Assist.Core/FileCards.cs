using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using AI.Assist.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AI.Assist.Core;

/// <summary>Builds the one-line card of each source file: where it is, what it is for, what it holds.</summary>
public interface IFileCards
{
    IEnumerable<FileCard> Build(IndexRequest request, IReadOnlyCollection<FileSymbolInfo> symbols, CancellationToken cancellationToken);

    /// <summary>
    /// The media of a compilation can be different from the files on the disk: an editor passes the
    /// buffer a person is typing, which is what the map has to describe. <paramref name="sourceText"/>
    /// returns that text, or <c>null</c> to let the card be built from the file.
    /// </summary>
    IEnumerable<FileCard> Build(IndexRequest request, IReadOnlyCollection<FileSymbolInfo> symbols, Func<string, string?> sourceText, CancellationToken cancellationToken);
}

/// <summary>Builds the card of every mapped file of a project.</summary>
public sealed class FileCards : IFileCards
{
    private readonly IHashing _hashing;
    private readonly IMapPaths _paths;
    private readonly IRoleClassifier _roles;

    public FileCards(IHashing hashing, IMapPaths paths, IRoleClassifier roles)
    {
        _hashing = hashing;
        _paths = paths;
        _roles = roles;
    }

    public IEnumerable<FileCard> Build(IndexRequest request, IReadOnlyCollection<FileSymbolInfo> symbols, CancellationToken cancellationToken) =>
        Build(request, symbols, _ => null, cancellationToken);

    public IEnumerable<FileCard> Build(
        IndexRequest request,
        IReadOnlyCollection<FileSymbolInfo> symbols,
        Func<string, string?> sourceText,
        CancellationToken cancellationToken)
    {
        var baseDirectory = _paths.TrimTrailingSlash(request.BaseDirectory);

        // Symbols per file, so a card can say how much of the project a file carries.
        var publicCount = new Dictionary<string, int>(StringComparer.Ordinal);
        var summaryByFile = new Dictionary<string, string>(StringComparer.Ordinal);
        var summaryIsExported = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var symbol in symbols)
        {
            int count;
            publicCount.TryGetValue(symbol.File, out count);
            if (symbol.IsExported)
            {
                count++;
            }

            publicCount[symbol.File] = count;

            // The documented type of the file describes it; a member summary never wins over a type.
            // A documented public type wins over an internal one, because the card answers what the
            // file contributes to its consumers, not what its helpers do.
            if (!symbol.IsType || string.IsNullOrEmpty(symbol.Documentation))
            {
                continue;
            }

            bool exported;
            summaryIsExported.TryGetValue(symbol.File, out exported);
            if (!summaryByFile.ContainsKey(symbol.File) || (symbol.IsExported && !exported))
            {
                summaryByFile[symbol.File] = symbol.Documentation;
                summaryIsExported[symbol.File] = symbol.IsExported;
            }
        }

        var files = new List<string>(request.SourceFiles);
        files.Sort(StringComparer.Ordinal);
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!request.IsMapped(file))
            {
                continue;
            }

            var relative = _paths.Relative(baseDirectory, file);
            var text = sourceText(file);
            if (text == null)
            {
                if (!File.Exists(file))
                {
                    continue;
                }

                text = File.ReadAllText(file);
            }

            var bytes = Encoding.UTF8.GetByteCount(text);
            var lineCount = CountLines(text);
            var role = _roles.Classify(request.ProjectPath, relative);

            string summary;
            if (!summaryByFile.TryGetValue(relative, out summary))
            {
                summary = string.Empty;
            }

            var card = new FileCard
            {
                Path = relative,
                Role = role,
                Project = request.ProjectName,
                Framework = request.Framework,
                Sha256 = _hashing.Sha256(text),
                Bytes = bytes,
                Lines = lineCount,
                Language = "csharp",
                PublicSymbols = CountOf(publicCount, relative),
                Summary = summary,
                Head = Head(text)
            };

            if (request.Compact)
            {
                // A test project says what it checks, not which helpers it holds.
                card.PublicSymbols = 0;
                card.Head = string.Empty;
            }

            yield return card;
        }
    }

    private int CountOf(Dictionary<string, int> counts, string key)
    {
        int value;
        return counts.TryGetValue(key, out value) ? value : 0;
    }

    private int CountLines(string text)
    {
        if (text.Length == 0)
        {
            return 0;
        }

        var lines = 1;
        foreach (var symbol in text)
        {
            if (symbol == '\n')
            {
                lines++;
            }
        }

        return text[text.Length - 1] == '\n' ? lines - 1 : lines;
    }

    /// <summary>The first line that carries code, with a namespace or a using added as context.</summary>
    private string Head(string text)
    {
        using (var reader = new StringReader(text))
        {
            string? line;
            var firstCode = string.Empty;
            while ((line = reader.ReadLine()) != null)
            {
                var trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }

                if (trimmed.StartsWith("using ", StringComparison.Ordinal))
                {
                    continue;
                }

                firstCode = trimmed;
                break;
            }

            firstCode = Redact(firstCode);
            if (firstCode.Length > 160)
            {
                firstCode = firstCode.Substring(0, 157) + "...";
            }

            return firstCode;
        }
    }

    /// <summary>
    /// Replaces every string and character literal of a line with a placeholder. The map is an index
    /// of declarations, never a copy of the code: a head that carried the literal of a first line
    /// would put a secret or a message into files.ndjson, which the format promises never to hold.
    /// The line is read with the lexer of Roslyn, so every spelling of a literal is covered: regular,
    /// verbatim, interpolated, raw, UTF-8, and one left unterminated at the end of the line.
    /// </summary>
    private string Redact(string line)
    {
        var tokens = SyntaxFactory.ParseTokens(line);
        var builder = new StringBuilder(line.Length);
        var position = 0;
        foreach (var token in tokens)
        {
            if (token.Span.Length == 0 || token.Span.Start < position)
            {
                continue;
            }

            builder.Append(line, position, token.Span.Start - position);
            if (IsLiteral(token.Kind()))
            {
                builder.Append("<literal>");
            }
            else
            {
                builder.Append(line, token.Span.Start, token.Span.Length);
            }

            position = token.Span.End;
        }

        if (position < line.Length)
        {
            builder.Append(line, position, line.Length - position);
        }

        return builder.ToString();
    }

    private static bool IsLiteral(SyntaxKind kind)
    {
        switch (kind)
        {
            case SyntaxKind.StringLiteralToken:
            case SyntaxKind.InterpolatedStringToken:
            case SyntaxKind.SingleLineRawStringLiteralToken:
            case SyntaxKind.MultiLineRawStringLiteralToken:
            case SyntaxKind.Utf8StringLiteralToken:
            case SyntaxKind.Utf8SingleLineRawStringLiteralToken:
            case SyntaxKind.Utf8MultiLineRawStringLiteralToken:
            case SyntaxKind.CharacterLiteralToken:
                return true;
            default:
                return false;
        }
    }
}
