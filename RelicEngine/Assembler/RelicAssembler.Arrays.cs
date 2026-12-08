using System;
using System.Text.RegularExpressions;

namespace RelicEngine.Assembler;

partial class RelicAssembler
{
    // lang=regex
    const string separator = @"(\s|/\*[^*]*\*+([^/*][^*]*\*+)*/)+";

    static readonly Regex arrayLineRegex = new($@"^{ws}{operand}({separator}{operand})*{ws}$", regexOptions);

    private void ArrayLine(ReadOnlyMemory<char> line)
    {
        if(arrayLineRegex.Match(line) is not { Success: true } match)
        {
            throw new ArgumentException($"'{line}' is not recognized as array elements.", nameof(line));
        }
        var operandCaptures = match.Groups["op"].Captures;
        var typeCaptures = match.Groups["type"].Captures;
        for(int i = 0; i < operandCaptures.Count; i++)
        {
            InlineOperand(line.Slice(operandCaptures[i].ValueSpan), line.Slice(typeCaptures[i].ValueSpan));
        }
    }

    private void InlineOperand(ReadOnlyMemory<char> operandText, ReadOnlyMemory<char> typeText)
    {
        // Constants are appended to the array
        if(indexingOperand.IsMatch(operandText.Span))
        {
            throw new ArgumentException($"'{operandText}' is not a constant value.", nameof(operandText));
        }
        var operand = ParseOperandDefinition(operandText, typeText);
        if(!operand.Source.TryGetImmediate(out _))
        {
            throw new ArgumentException($"'{operandText}' is not bound to a constant value.", nameof(operandText));
        }
    }
}
