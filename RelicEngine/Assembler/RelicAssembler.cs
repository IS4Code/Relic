using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using RelicEngine.Memory;

namespace RelicEngine.Assembler;

public partial class RelicAssembler
{
    public Program Program { get; }

    bool blockComment;
    Anchor? activeAnchor;
    Typed<BigInteger> anchorIndex;
    Typed<BigInteger?> declaredExtents;
    Mode mode;

    enum Mode
    {
        Top,
        Function,
        Array
    }

    public RelicAssembler() : this(new())
    {

    }

    public RelicAssembler(Program program)
    {
        Bindings = default;

        Program = program;
    }

    const RegexOptions regexOptions = RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture | RegexOptions.Singleline;

    public void Assemble(TextReader reader)
    {
        while(reader.ReadLine() is { } line)
        {
            Line(line.AsMemory());
        }
        try
        {
            if(mode != Mode.Top)
            {
                mode = Mode.Top;
                ExitScope();
                throw new ArgumentException("Unexpected end of file ('end' missing).", nameof(reader));
            }
        }
        finally
        {
            if(blockComment)
            {
                blockComment = false;
                throw new ArgumentException("Unexpected end of file ('*/' missing).", nameof(reader));
            }
        }
    }

    public void Finish()
    {
        var undefined = new List<string>();
        foreach(var binding in unresolved.Values.SelectMany(list => list).Distinct().ToList())
        {
            // Registered since
            for(int i = 0; i < binding.Remaining; i++)
            {
                if(Program.SymbolRegistry.TryGetValue(binding.Candidates[i], out var symbol))
                {
                    TryFill(binding, i, SymbolToBinding(symbol));
                }
            }
            if(!binding.Bound)
            {
                var name = binding.Candidates[^1];
                undefined.Add(binding.Mismatch is { } mismatch ? $"{name} ({mismatch})" : name);
            }
        }
        if(undefined.Count > 0)
        {
            throw new ArgumentException($"Undefined names: {String.Join(", ", undefined.Distinct())}.");
        }
    }

    // lang=regex
    const string ws = @"(\s|/\*[^*]*\*+([^/*][^*]*\*+)*/)*";

    static readonly SearchValues<char> lineSpecials = SearchValues.Create("/'\"$");

    private ReadOnlyMemory<char> StripComments(ReadOnlyMemory<char> line)
    {
        var span = line.Span;
        if(blockComment)
        {
            int endAt = span.IndexOf("*/", StringComparison.Ordinal);
            if(endAt == -1)
            {
                return ReadOnlyMemory<char>.Empty;
            }
            span = span.Slice(endAt + 2);
            blockComment = false;
        }

        int start = 0;
        while(span.Slice(start).IndexOfAny(lineSpecials) is var slashAt and not -1)
        {
            slashAt += start;
            if(span[slashAt] == '$')
            {
                // Skip symbol name
                start = FindSymbolEnd(span, slashAt + 1);
                continue;
            }
            if(span[slashAt] is var quote and ('\'' or '"'))
            {
                // Skip character or string literal
                int closeAt = FindClosingQuote(span, slashAt + 1, quote);
                if(closeAt == -1)
                {
                    // Unterminated - error
                    break;
                }
                start = closeAt + 1;
                continue;
            }
            if(slashAt + 1 >= span.Length)
            {
                break;
            }
            var next = span[slashAt + 1];
            if(next == '/')
            {
                span = span.Slice(0, slashAt);
                break;
            }
            if(next != '*')
            {
                start = slashAt + 1;
                continue;
            }

            int endOffset = span.Slice(slashAt + 2).IndexOf("*/", StringComparison.Ordinal);
            if(endOffset == -1)
            {
                // Past the end of the line
                span = span.Slice(0, slashAt);
                blockComment = true;
                break;
            }
            
            // Ignore comment (whitespace inside instruction)
            start = slashAt + 2 + endOffset + 2;
        }

        return line.Slice(span.Trim());
    }

    private static int FindSymbolEnd(ReadOnlySpan<char> span, int start)
    {
        int end = start;
        int depth = 0;
        for(int i = start; i < span.Length; i++)
        {
            var c = span[i];
            var category = Char.GetUnicodeCategory(c);
            if(Char.IsWhiteSpace(c) || (c == ',' && depth == 0) || category == UnicodeCategory.Control || (category == UnicodeCategory.ClosePunctuation && depth == 0))
            {
                break;
            }
            if(category == UnicodeCategory.OpenPunctuation)
            {
                depth++;
            }
            else if(category == UnicodeCategory.ClosePunctuation)
            {
                depth--;
            }
            if(depth == 0)
            {
                // Longest balanced name
                end = i + 1;
            }
        }
        return end;
    }

    private static bool IsSymbolName(ReadOnlySpan<char> span)
    {
        return span.Length > 1 && span[0] == '$' && FindSymbolEnd(span, 1) == span.Length;
    }

    private static int FindClosingQuote(ReadOnlySpan<char> span, int start, char quote)
    {
        for(int i = start; i < span.Length; i++)
        {
            if(span[i] == '\\')
            {
                i++;
            }
            else if(span[i] == quote)
            {
                return i;
            }
        }
        return -1;
    }

    static readonly Regex topRegex = new($@"^({ws}(?<func>{identifier}){ws}\(\){ws}|{ws}(?<array>{identifier}){ws}\[(?<sizes>[^\]]*)\]{ws}|{ws})$", regexOptions);
    static readonly Regex blockRegex = new($@"^{ws}(?<end>end{ws})?$", regexOptions);
    static readonly Regex bindRegex = new($@"^{ws}(?<name>{identifier}){ws}:=(?<address>{ws}&)?{op}$", regexOptions);
    private void Line(ReadOnlyMemory<char> line)
    {
        line = StripComments(line);
        if(line.IsEmpty)
        {
            return;
        }
        if(bindRegex.Match(line) is { Success: true } bindMatch)
        {
            var (name, operand, type) = (line.Slice(bindMatch.Groups["name"].ValueSpan), line.Slice(bindMatch.Groups["op"].ValueSpan), line.Slice(bindMatch.Groups["type"].ValueSpan));
            if(bindMatch.Groups["address"].Success)
            {
                BindAddress(name, operand, type);
            }
            else
            {
                BindOperand(name, operand, type);
            }
            return;
        }
        switch(mode)
        {
            case Mode.Top:
                if(topRegex.Match(line) is not { Success: true } match)
                {
                    throw new ArgumentException($"'{line}' was not recognized.", nameof(line));
                }

                if(match.Groups["func"] is { Success: true, ValueSpan: var funcName })
                {
                    EnterAnchor(line.Slice(funcName), Mode.Function);
                }
                else if(match.Groups["array"] is { Success: true, ValueSpan: var arrayName })
                {
                    EnterAnchor(line.Slice(arrayName), Mode.Array);
                    DeclareExtents(line.Slice(match.Groups["sizes"].ValueSpan));
                }
                return;
            case Mode.Function:
            case Mode.Array:
                if(blockRegex.Match(line) is { Success: true } blockMatch)
                {
                    if(blockMatch.Groups["end"].Success)
                    {
                        ExitAnchor();
                        break;
                    }
                    return;
                }
                if(mode == Mode.Array)
                {
                    ArrayLine(line);
                }
                else
                {
                    Instruction(line);
                }
                return;
        }

        activeAnchor = null;
        anchorIndex = default;
        mode = Mode.Top;
    }

    private void EnterAnchor(ReadOnlyMemory<char> name, Mode mode)
    {
        var anchor = Program.Memory.AddAnchor();
        BindSymbol(name, new(anchor));
        activeAnchor = anchor;
        anchorIndex = default;
        declaredExtents = default;
        this.mode = mode;
        EnterScope(bindingsNameTable.Add(name));
    }

    private void ExitAnchor()
    {
        foreach(var (type, extent) in declaredExtents)
        {
            if(extent is { } declared && anchorIndex[type] > BigInteger.Abs(declared))
            {
                throw new ArgumentException($"The array has {anchorIndex[type]} {type} elements which is more than its declared size {declared}.");
            }
        }
        FlushElements(declaredExtents);
        declaredExtents = default;
        ExitScope();
    }

    private void FlushElements(Typed<BigInteger?> declared = default)
    {
        var anchor = activeAnchor!;
        foreach(var (type, index) in anchorIndex)
        {
            if(declared[type] is not null)
            {
                // Already sized
                continue;
            }
            if(!anchor.Memory.Resize(new(anchor, type, index)))
            {
                throw new InvalidOperationException("Block does not fit in memory.");
            }
        }
    }
}
