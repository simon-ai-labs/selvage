namespace Selvage.Frontend.Ir
{
    /// <summary>
    /// Typing rules of the contract representation (spec/contract-ir-v1.md, section 3).
    /// Runs after binding and after every decoding of foreign data:
    /// wrong indices and types are rejected before an evaluator sees them.
    /// </summary>
    public static class IrTypeChecker
    {
        public static IReadOnlyList<string> Check(IrRule rule)
        {
            var errors = new List<string>();
            if (!SelvageRuleId.IsValid(rule.Id))
            {
                errors.Add("Rule ID '" + rule.Id + "' is invalid.");
            }

            if (rule.Observations is null ? !rule.Target.IsScalar : !Observations(rule, errors))
            {
                errors.Add("target: a rule about objects needs observations that fit its signature.");
                return errors;
            }

            if (rule.Requires != null)
            {
                Check(rule.Requires, rule, false, "requires", errors);
                if (rule.Requires.Type != IrType.Bool)
                {
                    errors.Add("requires: precondition must be Bool.");
                }
            }

            Check(rule.Ensures, rule, true, "ensures", errors);
            if (rule.Ensures.Type != IrType.Bool)
            {
                errors.Add("ensures: postcondition must be Bool.");
            }

            for (var i = 0; i < rule.Throws.Count; i++)
            {
                var path = "throws/" + i;
                Check(rule.Throws[i].Condition, rule, false, path, errors);
                Require(rule.Throws[i].Condition.Type == IrType.Bool, path, "the condition must be Bool.", errors);
                Require(IrExceptions.Known.Contains(rule.Throws[i].Exception), path, "the exception '" + rule.Throws[i].Exception + "' is not known.", errors);
            }

            return errors;
        }

        /// <summary>Every place starts at an argument or the result and goes on only from a reference; the precondition cannot read what the call leaves behind.</summary>
        private static bool Observations(IrRule rule, List<string> errors)
        {
            var before = errors.Count;
            var used = new HashSet<int>(rule.Throws.Select(t => t.Condition).Concat(rule.Requires is null ? [] : new[] { rule.Requires }).SelectMany(Indices));
            for (var i = 0; i < rule.Observations!.Count; i++)
            {
                var observation = rule.Observations[i];
                if (observation.Kind == IrObservationKind.Joined)
                {
                    // Every other place in it holds a string: an argument of that type or a field, which the DLL confirms by its type.
                    Require(observation.Places.All(p => IsWritten(observation, p) || p.Fields.Count > 0 || (p.Root == IrPlace.ResultRoot ? rule.Target.Result : p.Root >= 0 && p.Root < rule.Target.Arguments.Count ? rule.Target.Arguments[p.Root] : null)?.Name == IrText.Field.DeclaringType),
                        "observe/" + i, "only strings are joined.", errors);
                }

                if (observation.Kind == IrObservationKind.Asked)
                {
                    Asked(rule, observation, "observe/" + i, errors);
                }

                if (observation is { Kind: IrObservationKind.Entry, Place: { Fields: { Count: 0 }, Root: var list } })
                {
                    Require((list == IrPlace.ResultRoot ? rule.Target.Result : list >= 0 && list < rule.Target.Arguments.Count ? rule.Target.Arguments[list] : null)?.Element != null, "observe/" + i, "only an array or a list has an entry at a position.", errors);
                }

                if (observation.Kind == IrObservationKind.Items)
                {
                    Entries(rule, observation, "observe/" + i, used.Contains(i), errors);
                }

                foreach (var place in observation.Places)
                {
                    var root = place.Root == IrPlace.ResultRoot ? rule.Target.Result
                        : place.Root >= 0 && place.Root < rule.Target.Arguments.Count ? rule.Target.Arguments[place.Root] : null;
                    var path = "observe/" + i;
                    Require(root != null && (place.Fields.Count == 0 && observation.Kind == IrObservationKind.Value ? root.Scalar == observation.Type : place.Fields.Count == 0 && IsWritten(observation, place) ? root.Scalar is IrType.Int32 or IrType.Int64 : place.Fields.Count == 0 && (ReferenceEquals(place, observation.UpTo) || (observation.Kind == IrObservationKind.Entry && ReferenceEquals(place, observation.Other))) ? root.Scalar == IrType.Int32 : place.Fields.Count == 0 && ReferenceEquals(place, observation.Key?.Place) || root.IsReference && (place.Fields.Count == 0 || (root.Element != null) == IrArray.IsStep(place.Fields[0]))),
                        path, "the place does not fit the signature.", errors);
                    Require(place.Root != IrPlace.ResultRoot || (!place.Old && !used.Contains(i)), path, "the result does not exist before the call.", errors);
                    Require(place.Old || (place.Fields.Count == 0 && observation.Kind != IrObservationKind.Items && !IsListOf(observation, place)) || !used.Contains(i), path, "the precondition reads fields as they are before the call.", errors);
                }
            }

            // The methods that count do it for one comparison (ADR-14, ADR-73).
            Require(rule.Observations.Count(o => o.AnyOrder) <= 1, "observe", "a rule compares at most one pair of arrays or lists in any order.", errors);
            return errors.Count == before;
        }

        /// <summary>The array or the list whose entry is read: also without a field on the way its content is that before or after the call.</summary>
        private static bool IsListOf(IrObservation observation, IrPlace place) => observation.Kind == IrObservationKind.Entry && ReferenceEquals(place, observation.Place);

        private static bool IsWritten(IrObservation observation, IrPlace place) => observation.Text != null && observation.Text.All.Any(t => t.IsNumber && ReferenceEquals(t.Place, place));

        /// <summary>Only a set, a list or a dictionary is asked, and only for a number, a truth value or a string.</summary>
        private static void Asked(IrRule rule, IrObservation observation, string path, List<string> errors)
        {
            IrSlot? Root(IrPlace place) => place.Fields.Count > 0 ? null : place.Root == IrPlace.ResultRoot ? rule.Target.Result
                : place.Root >= 0 && place.Root < rule.Target.Arguments.Count ? rule.Target.Arguments[place.Root] : null;
            Require(Root(observation.Place) is not { } asked || asked.IsKeyed || asked.IsList, path, "only a set, a list or a dictionary is asked for a key.", errors);
            Require(observation.Type is IrType.Bool or IrType.Int32 or IrType.Int64, path, "the answer is Bool, Int32 or Int64.", errors);
            Require(observation.Key!.Place is not { } place || Root(place) is not { } key || (observation.Key.IsText ? key.Name == IrText.Field.DeclaringType : key.Number != null || key.Scalar == IrType.Bool), path, "the key is a number, a truth value or a string.", errors);
        }

        /// <summary>The comparison of two entries is a rule of its own about the entries, the arguments and the result of the call.</summary>
        private static void Entries(IrRule rule, IrObservation observation, string path, bool before, List<string> errors)
        {
            IrSlot? Compared(IrPlace p) => p.Fields.Count > 0 ? null : p.Root == IrPlace.ResultRoot ? rule.Target.Result : p.Root >= 0 && p.Root < rule.Target.Arguments.Count ? rule.Target.Arguments[p.Root] : null;
            if (Compared(observation.Place) is not { Element: { } first } left || Compared(observation.Other!) is not { Element: { } second } right || left.IsList != right.IsList)
            {
                errors.Add(path + ": only parameters and results that are arrays or lists are compared entry by entry.");
                return;
            }

            var entry = new IrRule("ENTRY", new IrTarget("", "", "", false, new[] { first, second }.Concat(rule.Target.Arguments).ToList(), rule.Target.Result.Scalar is null ? IrSlot.Void : rule.Target.Result), null, observation.Equal!, observation.Entries);
            Require(observation.Entries.All(e => e.Kind != IrObservationKind.Items), path, "entries are not compared as arrays.", errors);
            var places = observation.Entries.SelectMany(e => e.Places).ToList();
            Require(!before || places.TrueForAll(p => p.Root != IrPlace.ResultRoot), path, "the result does not exist before the call.", errors);
            Require(!before || places.TrueForAll(p => p.Old || p.Fields.Count == 0), path, "the precondition reads fields as they are before the call.", errors);
            Require(!observation.IsCount || (!observation.AnyOrder && observation.Place.Equals(observation.Other)), path, "only the entries of one array or list are counted.", errors);
            Require(!observation.AnyOrder || places.TrueForAll(p => p.Root is 0 or 1), path, "a comparison in any order reads nothing but the entries.", errors);
            errors.AddRange(Check(entry).Select(e => path + "/" + e));
        }

        private static HashSet<int> Indices(IrExpr e)
        {
            var found = new HashSet<int>();
            if (e.Kind == IrKind.Param)
            {
                found.Add(e.Index);
            }

            foreach (var child in e.Children)
            {
                found.UnionWith(Indices(child));
            }

            return found;
        }

        private static void Check(IrExpr e, IrRule rule, bool resultAllowed, string path, List<string> errors)
        {
            for (var i = 0; i < e.Children.Count; i++)
            {
                Check(e.Children[i], rule, resultAllowed, path + "/" + i, errors);
            }

            switch (e.Kind)
            {
                case IrKind.Const:
                    if (!IrConstants.IsValid(e.Type, e.Value))
                    {
                        errors.Add(path + ": constant '" + e.Value + "' does not fit " + e.Type + ".");
                    }

                    break;
                case IrKind.Param:
                    if (e.Index < 0 || e.Index >= rule.Inputs.Count)
                    {
                        errors.Add(path + ": parameter index " + e.Index + " is outside the signature.");
                    }
                    else if (rule.Inputs[e.Index] != e.Type)
                    {
                        errors.Add(path + ": parameter " + e.Index + " has type " + rule.Inputs[e.Index] + ", not " + e.Type + ".");
                    }

                    break;
                case IrKind.Result:
                    if (!resultAllowed)
                    {
                        errors.Add(path + ": the result is not available in the precondition.");
                    }
                    else if (rule.Target.Result.Scalar != e.Type)
                    {
                        errors.Add(path + ": result has type " + rule.Target.Result.Kind + ", not " + e.Type + ".");
                    }

                    break;
                case IrKind.Unary:
                    if (e.Children.Count != 1)
                    {
                        errors.Add(path + ": unary needs exactly one operand.");
                    }
                    else if (e.Op == IrOp.Not)
                    {
                        Require(IrTyping.Negation(e.Type, e.Children[0].Type, e.Checked), path, "not expects Bool without overflow mode.", errors);
                    }
                    else if (e.Op == IrOp.IsNaN)
                    {
                        Require(!e.Checked && e.Type == IrType.Bool && e.Children[0].Type is IrType.Single or IrType.Double, path, "isnan expects Single or Double and returns Bool without overflow mode.", errors);
                    }
                    else if (e.Op == IrOp.Neg)
                    {
                        Require(IrTyping.Minus(e.Type, e.Children[0].Type) || Exact(e, e.Type) || Floating(e, e.Type), path,
                            e.Type is IrType.Single or IrType.Double ? "neg expects the same floating-point type without overflow mode." : "neg expects a signed integer operand of the same type.", errors);
                    }
                    else
                    {
                        errors.Add(path + ": operator " + e.Op + " is not unary.");
                    }

                    break;
                case IrKind.Binary:
                    if (e.Children.Count != 2)
                    {
                        errors.Add(path + ": binary needs exactly two operands.");
                        break;
                    }

                    var l = e.Children[0].Type;
                    var r = e.Children[1].Type;
                    switch (e.Op)
                    {
                        case IrOp.Add:
                        case IrOp.Sub:
                        case IrOp.Mul:
                            Require(IrTyping.Arithmetic(e.Type, l, r) || (Exact(e, e.Type) && !(e.Op == IrOp.Mul && e.Type == IrType.Decimal)), path, e.Op + " expects two integers of the result type.", errors);
                            break;
                        case IrOp.Div:
                        case IrOp.Rem:
                        case IrOp.BitAnd:
                        case IrOp.BitOr:
                        case IrOp.BitXor:
                            Require(IrTyping.Unmoded(e.Type, l, r, e.Checked), path, e.Op + " expects two integers of the result type without overflow mode.", errors);
                            break;
                        case IrOp.Lt:
                        case IrOp.Le:
                        case IrOp.Gt:
                        case IrOp.Ge:
                            Require(IrTyping.Ordering(e.Type, l, r, e.Checked) || (e.Type == IrType.Bool && (Exact(e, l) || Floating(e, l))), path,
                                e.Op + (l is IrType.Single or IrType.Double ? " expects two operands of the same floating-point type without overflow mode." : " expects two integers of the same type."), errors);
                            break;
                        case IrOp.Eq:
                        case IrOp.Ne:
                            Require(IrTyping.Equality(e.Type, l, r, e.Checked), path, e.Op + " expects two operands of the same type.", errors);
                            break;
                        case IrOp.And:
                        case IrOp.Or:
                            Require(IrTyping.Logic(e.Type, l, r, e.Checked), path, e.Op + " expects two Bool operands.", errors);
                            break;
                        default:
                            errors.Add(path + ": operator " + e.Op + " is not binary.");
                            break;
                    }

                    break;
                case IrKind.Cond:
                    if (e.Children.Count != 3)
                    {
                        errors.Add(path + ": cond needs exactly three operands.");
                    }
                    else
                    {
                        Require(IrTyping.Conditional(e.Type, e.Children[0].Type, e.Children[1].Type, e.Children[2].Type), path, "cond expects Bool and two branches of the result type.", errors);
                    }

                    break;
                case IrKind.Widen:
                    Require(e.Children.Count == 1 && IrTyping.Widening(e.Type, e.Children[0].Type), path, "widen widens exactly Int32 or UInt32 to Int64.", errors);
                    break;
                case IrKind.WidenUn:
                    Require(e.Children.Count == 1 && IrTyping.UnsignedWidening(e.Type, e.Children[0].Type), path, "widenun widens exactly UInt32 to UInt64.", errors);
                    break;
                case IrKind.WidenBig:
                    Require(e.Type == IrType.BigInteger && e.Children.Count == 1 && e.Children[0].Type is IrType.Int32 or IrType.Int64, path, "widenbig widens exactly Int32 or Int64 to BigInteger.", errors);
                    break;
                case IrKind.WidenDec:
                    Require(e.Type == IrType.Decimal && e.Children.Count == 1 && e.Children[0].Type is IrType.Int32 or IrType.Int64, path, "widendec widens exactly Int32 or Int64 to Decimal.", errors);
                    break;
                default:
                    errors.Add(path + ": unknown node.");
                    break;
            }
        }

        private static bool Floating(IrExpr e, IrType operands)
            => operands is IrType.Single or IrType.Double && !e.Checked && e.Children.All(c => c.Type == operands);

        /// <summary>An operator over BigInteger or decimal, whose operands all have this type. It has no overflow mode: nothing overflows there, or it always throws.</summary>
        private static bool Exact(IrExpr e, IrType operands) => operands is IrType.BigInteger or IrType.Decimal && !e.Checked && e.Children.All(c => c.Type == operands);

        private static void Require(bool ok, string path, string message, List<string> errors)
        {
            if (!ok)
            {
                errors.Add(path + ": " + message);
            }
        }
    }

    /// <summary>Copy of the ID rule from Selvage.Contracts, so that the frontend does not need this reference.</summary>
    public static class SelvageRuleId
    {
        public static bool IsValid(string? id)
        {
            if (id is null || id.Length == 0 || id.Length > 16 || id[0] < 'A' || id[0] > 'Z')
            {
                return false;
            }

            foreach (var c in id)
            {
                if (!((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')))
                {
                    return false;
                }
            }

            return true;
        }
    }

    public static class IrConstants
    {
        public static bool IsValid(IrType type, string? value)
        {
            if (value is null)
            {
                return false;
            }

            if (type == IrType.Bool)
            {
                return value == "true" || value == "false";
            }

            if (!System.Numerics.BigInteger.TryParse(value, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var n))
            {
                return false;
            }

            // Canonical form: no leading zeros, no plus sign, no "-0".
            if (n.ToString(System.Globalization.CultureInfo.InvariantCulture) != value)
            {
                return false;
            }

            if (type is IrType.Single or IrType.Double)
            {
                return n.Sign >= 0 && n <= (type == IrType.Single ? uint.MaxValue : ulong.MaxValue);
            }

            // The nearest decimal to a decimal is itself.
            return type == IrType.Decimal ? IrDecimal.Round(n) == n : type == IrType.BigInteger || IrNumbers.Of(type)!.Value.Contains(n);
        }
    }
}
