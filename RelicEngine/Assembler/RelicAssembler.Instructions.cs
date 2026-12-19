using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using RelicEngine.Execution;
using RelicEngine.Memory;

namespace RelicEngine.Assembler;

partial class RelicAssembler
{
    // lang=regex
    const string symbolName = @"(?>\$((?<bracket>\p{Ps})|(?<-bracket>\p{Pe})|(?(bracket),|(?!))|[^\s\p{Cc}\p{Ps}\p{Pe},])+(?(bracket)(?!)))";

    // lang=regex
    const string atom = $@"-?[\w.]+|'([^'\\]|\\.)+'|""([^""\\]|\\.)*""|\{{([^{{}}'""/$]|/(?!\*)|/\*[^*]*\*+([^/*][^*]*\*+)*/|'([^'\\]|\\.)+'|""([^""\\]|\\.)*""|{symbolName})*\}}|{symbolName}";

    // Unspecified type must be captured as empty
    // lang=regex
    const string operand = $@"(?<op>({atom})({ws}\[{group}\])*)({ws}:{ws}(?<type>[ifs]|m\d+)|(?<type>))";

    // lang=regex
    const string op = $@"{ws}{operand}{ws}";

    // lang=regex
    const string group = @"([^][]|(?<open>\[)|(?<-open>\]))*(?(open)(?!))";

    static readonly InstructionRegistry instructions = new() {
        { $@"{op}={op}(\+{op})+", OpCode.Add },
        { $@"{op}={op}(-{op})+", OpCode.Sub },
        { $@"{op}={op}(\*{op})+", OpCode.Mul },
        { $@"{op}={op}(\^\*{op})+", OpCode.InvMul },
        { $@"{op}={op}(/{op})+", OpCode.Div },
        { $@"{op}={op}(%{op})+", OpCode.Mod },
        { $@"{op}={op}(>{op})+", OpCode.Gt },
        { $@"{op}={op}(>={op})+", OpCode.Gte },
        { $@"{op}={op}(<{op})+", OpCode.Lt },
        { $@"{op}={op}(<={op})+", OpCode.Lte },
        { $@"{op}={op}(=={op})+", OpCode.Eq },
        { $@"{op}={op}(!={op})+", OpCode.Neq },
        { $@"{op}\+={op}(\+{op})*", OpCode.Add, true },
        { $@"{op}-={op}(\+{op})*", OpCode.Sub, true },
        { $@"{op}\*={op}(\*{op})*", OpCode.Mul, true },
        { $@"{op}\^\*={op}(\^\*{op})*", OpCode.InvMul, true },
        { $@"{op}/={op}(\*{op})*", OpCode.Div, true },
        { $@"{op}%={op}", OpCode.Mod, true },
        { $@"{op}={op}\+{ws}", OpCode.Incr },
        { $@"{op}={op}-{ws}", OpCode.Decr },
        { $@"{op}={ws}-(?!\d){op}", OpCode.Neg },
        { $@"{op}={ws}\^{op}", OpCode.Inv },
        { $@"{op}\+\+{ws}", OpCode.Incr, true },
        { $@"{op}--{ws}", OpCode.Decr, true },
        { $@"{op}=-{ws}", OpCode.Neg, true },
        { $@"{op}=\^{ws}", OpCode.Inv, true },
        { $@"{op}={op}", OpCode.Copy },
        { $@"{ws}&{op}\[{op}\]{ws}={ws}&{op}", OpCode.Lea },
        { $@"({op}(,{op})*=)?(?<target>{op})\(({op}(,{op})*|{ws})\){ws}", OpCode.Call },
        { $@"{ws}\#{op}={op}", OpCode.ReDim },
        { $@"{ws}\#{op}\+={op}", OpCode.ReDimAdd },
        { $@"{ws}\#{op}-={op}", OpCode.ReDimSub },
        { $@"{op}={ws}\#{op}", OpCode.GetDim },
        { ws, OpCode.Nop }
    };

    static readonly Regex condRegex = new($@"^{op}\?{ws}", regexOptions);
    static readonly Regex tailRegex = new($@"^{ws}:", regexOptions);
    static readonly Regex instructionRegex = instructions.Regex;

    private void Instruction(ReadOnlyMemory<char> instruction)
    {
        var flags = InstructionFlags.None;

        (ReadOnlyMemory<char> operand, ReadOnlyMemory<char> type)? condition = null;
        if(condRegex.Match(instruction) is { Success: true } cond)
        {
            condition = (instruction.Slice(cond.Groups["op"].ValueSpan), instruction.Slice(cond.Groups["type"].ValueSpan));
            instruction = instruction.Slice(cond.Length);
            flags |= InstructionFlags.Conditional;
        }
        if(tailRegex.Match(instruction) is { Success: true } tail)
        {
            instruction = instruction.Slice(tail.Length);
            flags |= InstructionFlags.Returning;
        }

        if(instructionRegex.Match(instruction) is not { Success: true } instr)
        {
            throw new ArgumentException($"'{instruction}' is not recognized as an instruction.", nameof(instruction));
        }

        OpCode? opCode = null;
        foreach(Group group in instr.Groups)
        {
            if(group.Success && Int32.TryParse(group.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index > 0)
            {
                bool reflexive;
                (_, opCode, reflexive) = instructions[index - 1];
                if(reflexive)
                {
                    flags |= InstructionFlags.Reflexive;
                }
                break;
            }
        }

        if(opCode is not { } code)
        {
            throw new InvalidOperationException("Instruction cannot be parsed.");
        }

        var operandCaptures = instr.Groups["op"].Captures;
        var typeCaptures = instr.Groups["type"].Captures;
        var operandTexts = new List<(ReadOnlyMemory<char> operand, ReadOnlyMemory<char> type)>(operandCaptures.Count);
        var target = instr.Groups["target"];
        for(int i = 0; i < operandCaptures.Count; i++)
        {
            var operandText = (instruction.Slice(operandCaptures[i].ValueSpan), instruction.Slice(typeCaptures[i].ValueSpan));
            if(target.Success && operandCaptures[i].Index >= target.Index && operandCaptures[i].Index < target.Index + target.Length)
            {
                // Move call target to start
                operandTexts.Insert(0, operandText);
            }
            else
            {
                operandTexts.Add(operandText);
            }
        }

        SystemFunction? function = null;
        if(code == OpCode.Call && FindIntrinsic(operandTexts[0].operand, operandTexts[0].type) is { } intrinsic)
        {
            // Inlined
            code = intrinsic;
            operandTexts.RemoveAt(0);
        }
        else if(code == OpCode.Call)
        {
            function = FindSystemFunction(operandTexts[0].operand, operandTexts[0].type);
        }

        if(condition is { } conditionOperand)
        {
            operandTexts.Insert(0, conditionOperand);
        }
        int start = condition is null ? 0 : 1;
        bool duplicated = (flags & InstructionFlags.Reflexive) != 0;

        // Resolve types first
        var types = new OperandType?[operandTexts.Count];
        var overrides = new PrimitiveType?[operandTexts.Count];
        for(int i = 0; i < operandTexts.Count; i++)
        {
            var (operandText, typeText) = operandTexts[i];
            if(i >= start)
            {
                int operandIndex = duplicated && i > start ? i - start + 1 : i - start;
                overrides[i] = Signature.GetOverrideType(code, operandIndex);
            }
            types[i] = GetKnownType(operandText, typeText.IsEmpty ? null : ParseTypeName(typeText), overrides[i]);
        }
        if(!Signature.TryResolve(code, flags, types))
        {
            throw new ArgumentException($"'{instruction}' has operand types that are not valid for {code}.", nameof(instruction));
        }
        if(function is not null && !Signature.TryResolve(function.Signatures, InstructionFlags.None, types.AsSpan(start + 1), false))
        {
            // Arguments after the target
            throw new ArgumentException($"'{instruction}' has argument types that are not valid for '{operandTexts[start].operand}'.", nameof(instruction));
        }

        var anchor = activeAnchor!;
        var instructionSlot = anchorIndex.Symbolic++;

        var operands = new List<OperandDefinition>(operandTexts.Count);
        for(int i = 0; i < operandTexts.Count; i++)
        {
            var operandText = operandTexts[i].operand;
            if(types[i] is not { } type)
            {
                throw new ArgumentException($"The type of '{operandText}' cannot be inferred and must be specified.", nameof(instruction));
            }
            // Detaches type of value from operand type
            var valueType = overrides[i] is { } overridden ? new OperandType(overridden) : type;
            operands.Add(new(type, ParseOperandSource(operandText, valueType)));
        }

        anchor.SymbolicBlock.Write(instructionSlot, SymbolCache.Instructions[new Instruction(
            code,
            new(CollectionsMarshal.AsSpan(operands)),
            flags
        )]);
    }

    private OperandDefinition ParseOperandDefinition(ReadOnlyMemory<char> operandText, ReadOnlyMemory<char> typeText)
    {
        var type = GetKnownType(operandText, typeText.IsEmpty ? null : ParseTypeName(typeText), null) ?? throw new ArgumentException($"The type of '{operandText}' cannot be determined.", nameof(typeText));
        return new(type, ParseOperandSource(operandText, type));
    }

    private OperandType? GetKnownType(ReadOnlyMemory<char> operand, OperandType? suffix, PrimitiveType? overrideType)
    {
        operand = operand.Trim();
        if(IsSymbolName(operand.Span))
        {
            return suffix ?? PrimitiveType.Symbolic;
        }
        if(GetBlockItems(operand) is { } items)
        {
            if(items.Count == 0)
            {
                throw new ArgumentException($"'{operand}' has no items and cannot be an operand.", nameof(operand));
            }
            // Items agree on the value type
            OperandType? itemsType = overrideType is { } blockOverride ? new OperandType(blockOverride) : null;
            foreach(var (itemText, itemTypeText) in items)
            {
                if(GetKnownType(itemText, itemTypeText.IsEmpty ? null : ParseTypeName(itemTypeText), null) is not { } itemType)
                {
                    continue;
                }
                if(itemsType is { } known && known != itemType)
                {
                    throw new ArgumentException($"'{itemText}' in '{operand}' is {FormatType(itemType)}, not {FormatType(known)}.", nameof(operand));
                }
                itemsType = itemType;
            }
            if(overrideType is not null)
            {
                return suffix;
            }
            if(suffix is { } blockSuffix && itemsType is { } itemsKnown && blockSuffix != itemsKnown)
            {
                throw new ArgumentException($"The items of '{operand}' are {FormatType(itemsKnown)}, not {FormatType(blockSuffix)}.", nameof(operand));
            }
            return suffix ?? itemsType;
        }
        if(indexingOperand.Match(operand) is { Success: true } match)
        {
            var anchorText = operand.Slice(match.Groups["anchor"].ValueSpan).Trim();
            if(FindAddress(anchorText)?.Address is { } address)
            {
                CheckAddressType(anchorText, address, overrideType is { } addressOverride ? new OperandType(addressOverride) : suffix);
                return overrideType is null ? suffix ?? address.Type ?? address.InferredType : suffix;
            }
            return suffix ?? (overrideType is null ? InferIndexedType(anchorText) : null);
        }
        var valueType = overrideType is { } overridden ? new OperandType(overridden) : suffix;
        if(identifierRegex.IsMatch(operand.Span))
        {
            if(FindBinding(bindingsNameTable.Add(operand)) is not { } binding)
            {
                // Unbound
                return suffix;
            }
            var bound = CheckBindingType(operand, binding, valueType);
            return overrideType is null ? bound.Type : suffix;
        }
        if(overrideType is { } literalType)
        {
            if(DetectType(operand.Span) != literalType)
            {
                throw new ArgumentException($"'{operand}' is not a valid {literalType} literal.", nameof(operand));
            }
            return suffix;
        }
        return suffix ?? DetectLiteralType(operand.Span);
    }

    private static OperandType DetectLiteralType(ReadOnlySpan<char> span)
    {
        var type = DetectType(span);
        if(type != PrimitiveType.Modular)
        {
            return type;
        }
        // Modulus from literal
        OperandType? modular = null;
        if(!TryParseModular(span, out _, ref modular) || modular is not { } result)
        {
            throw new ArgumentException($"'{span}' is not a valid {type} literal.", nameof(span));
        }
        return result;
    }

    private OperandType? InferIndexedType(ReadOnlyMemory<char> anchorText)
    {
        if(FindImmediateSymbol(anchorText.Trim())?.Value is not Anchor anchor)
        {
            return null;
        }
        PrimitiveType? found = null;
        foreach(var (type, length) in anchor.Length)
        {
            if(length.IsZero)
            {
                continue;
            }
            if(found is not null)
            {
                return null;
            }
            found = type;
        }
        return found is PrimitiveType.Modular ? null : found;
    }

    private static (OperandType? Type, OperandSource Source) CheckBindingType(ReadOnlyMemory<char> name, BindingDefinition binding, OperandType? type)
    {
        if(binding.Address is not null)
        {
            throw new ArgumentException($"'{name}' is an address and must be indexed.", nameof(name));
        }
        if(binding.Indexed is { } indexed)
        {
            return (type ?? indexed.InferredType, indexed.Source);
        }
        if(binding.Operand is not { } operand)
        {
            throw new ArgumentException($"'{name}' is untyped and can only be inlined into arrays.", nameof(name));
        }
        if(type is { } expected && operand.Type != expected)
        {
            throw new ArgumentException($"'{name}' is bound to {FormatType(operand.Type)}, not {FormatType(expected)}.", nameof(name));
        }
        return (operand.Type, operand.Source);
    }

    private static string FormatType(OperandType type)
    {
        return type.PrimitiveType == PrimitiveType.Modular ? $"m{type.Size}" : type.PrimitiveType.ToString();
    }

    private OperandType ParseTypeName(ReadOnlyMemory<char> typeText)
    {
        var span = typeText.Span;
        var type = span[0] switch {
            'i' => PrimitiveType.Integer,
            'm' => PrimitiveType.Modular,
            'f' => PrimitiveType.Fractional,
            's' => PrimitiveType.Symbolic,
            _ => throw new ArgumentException($"'{span[0]}' does not indicate a recognized primitive type.", nameof(typeText))
        };
        if(type == PrimitiveType.Modular)
        {
            var sizeSpan = span.Slice(1);
            if(!BigInteger.TryParse(sizeSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var size) || size.Sign <= 0)
            {
                throw new ArgumentException($"'{sizeSpan}' is not a valid positive integer.", nameof(typeText));
            }
            Program.Memory.RegisterModulus(size);
            return new(type, size);
        }
        else if(span.Length != 1)
        {
            throw new ArgumentException($"'{typeText}' is not a valid primitive type.", nameof(typeText));
        }
        return type;
    }

    // lang=regex
    const string expr = @"([^][+*]|(?(open)[+*]|/\*[^*]*\*+([^/*][^*]*\*+)*/)|(?<open>\[)|(?<-open>\]))+(?(open)(?!))";

    // lang=regex
    const string factor = @"(?<factor>(?>([^][+*/\s]|/(?!\*)|(?<open>\[))([^][+*/]|/(?!\*)|(?(open)[+*/]|(?!))|(?<open>\[)|(?<-open>\]))*(?(open)(?!))))";

    // lang=regex
    const string term = $@"(?<term>{factor}({ws}\*{ws}{factor})*)";

    static readonly Regex indexingOperand = new($@"^(?<anchor>{expr})(?<![\s/]){ws}\[{ws}({term}({ws}\+{ws}{term})*)?{ws}\]$", regexOptions);
    private OperandSource ParseOperandSource(ReadOnlyMemory<char> operand, OperandType type)
    {
        operand = operand.Trim();
        if(IsSymbolName(operand.Span) || indexingOperand.Match(operand) is not { Success: true } match)
        {
            return Constant(operand, type);
        }
        return ParseIndex(operand, match, type);
    }

    private OperandSource ParseIndex(ReadOnlyMemory<char> operand, Match match, OperandType? type)
    {
        var anchorText = operand.Slice(match.Groups["anchor"].ValueSpan);
        OperandSource anchor;
        IndexSum index = default;
        if(FindAddress(anchorText.Trim()) is { Address: { } address } binding)
        {
            // Append to the address's index
            CheckAddressType(anchorText.Trim(), address, type);
            AppendDefinition(binding);
            anchor = address.Index.Anchor;
            index = address.Index.Sum;
        }
        else
        {
            anchor = ParseIndexPart(anchorText, PrimitiveType.Symbolic);
        }
        var factorCaptures = match.Groups["factor"].Captures;
        var terms = new List<IndexProduct>();
        var factors = new List<OperandSource>();
        int nextFactor = 0;
        foreach(Capture termCapture in match.Groups["term"].Captures)
        {
            int termEnd = termCapture.Index + termCapture.Length;
            factors.Clear();
            while(nextFactor < factorCaptures.Count && factorCaptures[nextFactor].Index < termEnd)
            {
                factors.Add(ParseIndexPart(operand.Slice(factorCaptures[nextFactor].ValueSpan), PrimitiveType.Integer));
                nextFactor++;
            }
            terms.Add(new(CollectionsMarshal.AsSpan(factors)));
        }
        return new(anchor, index.Concat(new IndexSum(terms)));
    }

    private OperandSource ParseIndexPart(ReadOnlyMemory<char> operand, OperandType type)
    {
        var source = ParseOperandSource(operand, type);
        if(source.TryGetImmediate(out int count) && count != 1)
        {
            throw new ArgumentException($"'{operand}' must be a single value in an index.", nameof(operand));
        }
        return source;
    }

    const string identifier = @"[^\W\d]\w*(\.[^\W\d]\w*)*";
    static readonly Regex identifierRegex = new($@"^{identifier}$", regexOptions);
    private List<(ReadOnlyMemory<char> Text, ReadOnlyMemory<char> Type)>? GetBlockItems(ReadOnlyMemory<char> operand)
    {
        var span = operand.Span;
        if(span.Length < 2 || span[0] != '{' || span[^1] != '}')
        {
            // Not a block
            return null;
        }
        // Items like in an array
        var content = operand.Slice(1, operand.Length - 2);
        if(emptyRegex.IsMatch(content.Span))
        {
            return new();
        }
        if(arrayLineRegex.Match(content) is not { Success: true } match)
        {
            throw new ArgumentException($"'{operand}' is not recognized as an array operand.", nameof(operand));
        }
        var operandCaptures = match.Groups["op"].Captures;
        var typeCaptures = match.Groups["type"].Captures;
        var items = new List<(ReadOnlyMemory<char>, ReadOnlyMemory<char>)>(operandCaptures.Count);
        for(int i = 0; i < operandCaptures.Count; i++)
        {
            items.Add((content.Slice(operandCaptures[i].ValueSpan), content.Slice(typeCaptures[i].ValueSpan)));
        }
        return items;
    }

    static readonly Regex emptyRegex = new($@"^{ws}$", regexOptions);

    private OperandSource ImmediateBlock(ReadOnlyMemory<char> operand, List<(ReadOnlyMemory<char> Text, ReadOnlyMemory<char> Type)> items, OperandType type)
    {
        int count = 0;
        foreach(var (itemText, _) in items)
        {
            if(!IsSymbolName(itemText.Span.Trim()) && indexingOperand.IsMatch(itemText.Span))
            {
                throw new ArgumentException($"'{itemText}' in '{operand}' is not a constant value.", nameof(operand));
            }
            if(!ParseOperandSource(itemText, type).TryGetImmediate(out int itemCount))
            {
                throw new ArgumentException($"'{itemText}' in '{operand}' is not bound to an constant value.", nameof(operand));
            }
            count += itemCount;
        }
        return new(count);
    }

    private OperandSource Constant(ReadOnlyMemory<char> literal, OperandType type)
    {
        var span = literal.Span;
        if(identifierRegex.IsMatch(span))
        {
            return UseBinding(literal, type);
        }
        if(IsSymbolName(span))
        {
            if(type != PrimitiveType.Symbolic)
            {
                throw new ArgumentException($"'{literal}' is not a valid {(PrimitiveType)type} literal.", nameof(literal));
            }
            var symbolic = activeAnchor!.SymbolicBlock;
            ref var symbolIndex = ref anchorIndex[PrimitiveType.Symbolic];
            symbolic.Write(symbolic.GetPhysicalIndex(symbolIndex++), SymbolFormatter.Parse(span.Slice(1)));
            return OperandSource.SingleImmediate;
        }
        if(GetBlockItems(literal) is { } items)
        {
            return ImmediateBlock(literal, items, type);
        }
        var anchor = activeAnchor!;
        PrimitiveType primitiveType = type;
        OperandType? modular = type;
        ref var index = ref anchorIndex[primitiveType];
        switch(primitiveType)
        {
            case PrimitiveType.Integer when TryParseInteger(span, out var integer, NumberStyles.AllowLeadingSign):
                anchor.IntegerBlock.Write(anchor.IntegerBlock.GetPhysicalIndex(index++), integer);
                return OperandSource.SingleImmediate;
            case PrimitiveType.Modular when TryParseModular(span, out var integer, ref modular):
                Program.Memory.RegisterModulus(modular.GetValueOrDefault().Size);
                anchor.ModularBlock.Write(anchor.ModularBlock.GetPhysicalIndex(index++), integer);
                return OperandSource.SingleImmediate;
            case PrimitiveType.Fractional when Fractional.TryParse(span, out var fractional):
                anchor.FractionalBlock.Write(anchor.FractionalBlock.GetPhysicalIndex(index++), fractional);
                return OperandSource.SingleImmediate;
            case PrimitiveType.Symbolic when TryParseCharacter(span, out var rune):
                anchor.SymbolicBlock.Write(anchor.SymbolicBlock.GetPhysicalIndex(index++), SymbolCache.Runes[rune]);
                return OperandSource.SingleImmediate;
            case PrimitiveType.Symbolic when TryUnescape(span, '"', out var text):
                int count = 0;
                foreach(var character in text.EnumerateRunes())
                {
                    // Constant rune symbol
                    anchor.SymbolicBlock.Write(anchor.SymbolicBlock.GetPhysicalIndex(index++), SymbolCache.Runes[character]);
                    count++;
                }
                return new(count);
        }
        throw new ArgumentException($"'{literal}' is not a valid {primitiveType} literal.", nameof(literal));
    }

    private static PrimitiveType DetectType(ReadOnlySpan<char> span)
    {
        if(!span.IsEmpty && span[0] is '\'' or '"' or '$')
        {
            return PrimitiveType.Symbolic;
        }
        if(span.StartsWith("0.", StringComparison.Ordinal) || span.StartsWith("1.", StringComparison.Ordinal))
        {
            return PrimitiveType.Fractional;
        }
        if(span.Contains('_'))
        {
            return PrimitiveType.Modular;
        }
        return PrimitiveType.Integer;
    }

    private static bool TryParseInteger(ReadOnlySpan<char> span, out BigInteger value, NumberStyles numberStyles = NumberStyles.None)
    {
        return
            BigInteger.TryParse(span, numberStyles, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryParseModular(ReadOnlySpan<char> span, out BigInteger value, ref OperandType? type)
    {
        var mod = type.GetValueOrDefault().Size;
        int separatorAt = span.IndexOf('_');
        if(separatorAt != -1)
        {
            if(
                !TryParseInteger(span.Slice(separatorAt + 1), out var parsedMod) ||
                parsedMod.Sign <= 0 ||
                (!mod.IsZero && parsedMod != mod)
            )
            {
                value = default;
                return false;
            }
            mod = parsedMod;
            span = span.Slice(0, separatorAt);
        }
        if(!TryParseInteger(span, out value) || value.Sign < 0 || value >= mod)
        {
            return false;
        }
        type = new OperandType(PrimitiveType.Modular, mod);
        return true;
    }

    private static bool TryParseCharacter(ReadOnlySpan<char> span, out Rune value)
    {
        if(
            !TryUnescape(span, '\'', out var text) ||
            Rune.DecodeFromUtf16(text, out value, out int consumed) != OperationStatus.Done ||
            consumed != text.Length
        )
        {
            value = default;
            return false;
        }
        return true;
    }

    private static bool TryUnescape(ReadOnlySpan<char> span, char quote, [MaybeNullWhen(false)] out string value)
    {
        value = null;
        if(span.Length < 2 || span[0] != quote || span[^1] != quote)
        {
            return false;
        }
        span = span[1..^1];
        var builder = new StringBuilder(span.Length);
        for(int i = 0; i < span.Length; i++)
        {
            var c = span[i];
            if(c == quote)
            {
                return false;
            }
            if(c != '\\')
            {
                builder.Append(c);
                continue;
            }
            if(++i >= span.Length)
            {
                return false;
            }
            switch(span[i])
            {
                case '\'': builder.Append('\''); break;
                case '"': builder.Append('"'); break;
                case '\\': builder.Append('\\'); break;
                case '0': builder.Append('\0'); break;
                case 'n': builder.Append('\n'); break;
                case 'r': builder.Append('\r'); break;
                case 't': builder.Append('\t'); break;
                case 'u':
                case 'U':
                {
                    int length = span[i] == 'u' ? 4 : 8;
                    if(
                        i + length >= span.Length ||
                        !UInt32.TryParse(span.Slice(i + 1, length), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code)
                    )
                    {
                        return false;
                    }
                    if(length == 4)
                    {
                        builder.Append((char)code);
                    }
                    else if(Rune.TryCreate(code, out var rune))
                    {
                        builder.Append(rune.ToString());
                    }
                    else
                    {
                        return false;
                    }
                    i += length;
                    break;
                }
                default:
                    return false;
            }
        }
        value = builder.ToString();
        return true;
    }

    sealed class InstructionRegistry : List<(string pattern, OpCode opCode, bool reflexive)>
    {
        Regex? regex;
        public Regex Regex => regex ??= BuildRegex();

        readonly Dictionary<(OpCode opCode, bool reflexive), string> patterns = new();

        public void Add([StringSyntax("Regex")] string pattern, OpCode opCode, bool reflexive = false)
        {
            base.Add((pattern, opCode, reflexive));
            patterns.Add((opCode, reflexive), pattern);
        }

        private Regex BuildRegex()
        {
            var sb = new StringBuilder();
            sb.Append("^(");
            bool first = true;
            int index = 1;
            foreach(var (pattern, _, _) in this)
            {
                if(first)
                {
                    first = false;
                }
                else
                {
                    sb.Append('|');
                }

                sb.Append("(?<");
                sb.Append(index++);
                sb.Append('>');
                sb.Append(pattern);
                sb.Append(')');
            }
            sb.Append(")$");
            return new(sb.ToString(), regexOptions);
        }
    }
}
