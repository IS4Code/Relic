using System;
using System.IO;
using System.Numerics;
using System.Text.RegularExpressions;
using RelicEngine.Memory;

namespace RelicEngine.Assembler;

public partial class RelicAssembler
{
    public Program Program { get; } = new();

    bool blockComment;
    Anchor? activeAnchor;
    Typed<BigInteger> anchorIndex;
    Mode mode;

    const RegexOptions regexOptions = RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture | RegexOptions.Singleline;

    public void Assemble(TextReader reader)
    {
        while(reader.ReadLine() is { } line)
        {
            Line(line.AsMemory());
        }
    }

    static readonly Regex lineRegex = new(@"(?<func>\w+)\s*\(\)", regexOptions);
    private void Line(ReadOnlyMemory<char> line)
    {
        var span = line.Span;
        if(blockComment)
        {
            int endAt = span.IndexOf("*/", StringComparison.Ordinal);
            if(endAt == -1)
            {
                return;
            }
            span = span.Slice(endAt + 2);
            blockComment = false;
        }

        int commentAt = span.IndexOf("//", StringComparison.Ordinal);
        if(commentAt != -1)
        {
            span = span.Slice(0, commentAt);
        }

        int startAt = span.IndexOf("/*", StringComparison.Ordinal);
        if(startAt != -1)
        {
            span = span.Slice(0, startAt);
            blockComment = true;
        }

        span = span.Trim();
        if(span.IsEmpty)
        {
            return;
        }

        line = line.Slice(span);
        switch(mode)
        {
            case Mode.Top:
                if(lineRegex.Match(line) is not { Success: true } match)
                {
                    throw new ArgumentException($"'{line}' was not recognized.", nameof(line));
                }
                if(match.Groups["func"] is { Success: true, ValueSpan: var funcName })
                {
                    // TODO Register name
                    activeAnchor = Program.Memory.AddAnchor();
                    anchorIndex = default;
                    mode = Mode.Function;
                }
                break;
            case Mode.Function:
                if(line.Span.Equals("end", StringComparison.Ordinal))
                {
                    activeAnchor = null;
                    anchorIndex = default;
                    break;
                }
                Instruction(line);
                break;
        }
    }

    enum Mode
    {
        Top,
        Function
    }
}
