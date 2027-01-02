namespace Selvage.Frontend.Ir
{
    /// <summary>
    /// Deterministic serialization of the contract representation: fixed key order,
    /// UTF-8 without BOM, LF, two spaces of indentation, trailing newline. The same
    /// rule yields the same bytes on every machine; source paths are not included. The number of a text is written
    /// as the <c>Int64</c> it was before 1.7.0, so that the digest of an approved contract stays; the text stands beside it.
    /// </summary>
    public static class IrJsonWriter
    {
        public const string DocumentSchema = IrRule.Schema;

        public static string Write(IReadOnlyList<IrRule> rules)
        {
            var ordered = new List<IrRule>(rules);
            ordered.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            var sb = new StringBuilder();
            sb.Append("{\n  \"schema\": \"").Append(DocumentSchema).Append("\",\n  \"rules\": [");
            for (var i = 0; i < ordered.Count; i++)
            {
                sb.Append(i == 0 ? "\n" : ",\n");
                WriteRule(sb, ordered[i], 4);
            }

            sb.Append(ordered.Count == 0 ? "]\n}\n" : "\n  ]\n}\n");
            return sb.ToString();
        }

        public static string WriteRule(IrRule rule)
        {
            var sb = new StringBuilder();
            WriteRule(sb, rule, 0);
            sb.Append('\n');
            return sb.ToString();
        }

        private static void WriteRule(StringBuilder sb, IrRule rule, int indent)
        {
            var pad = new string(' ', indent);
            sb.Append(pad).Append("{\n");
            sb.Append(pad).Append("  \"rule\": ").Append(Quote(rule.Id)).Append(",\n");
            sb.Append(pad).Append("  \"target\": {\n");
            sb.Append(pad).Append("    \"assembly\": ").Append(Quote(rule.Target.Assembly)).Append(",\n");
            sb.Append(pad).Append("    \"type\": ").Append(Quote(rule.Target.DeclaringType)).Append(",\n");
            sb.Append(pad).Append("    \"method\": ").Append(Quote(rule.Target.Method)).Append(",\n");
            if (rule.Observations != null)
            {
                sb.Append(pad).Append("    \"instance\": ").Append(rule.Target.IsInstance ? "true" : "false").Append(",\n");
            }

            sb.Append(pad).Append("    \"parameters\": [").Append(string.Join(", ", rule.Target.Declared.Select(p => Quote(p.Kind)))).Append("],\n");
            sb.Append(pad).Append("    \"returns\": ").Append(Quote(rule.Target.Result.Kind)).Append(",\n");
            sb.Append(pad).Append("    \"signature\": ").Append(Quote(rule.Target.Signature)).Append('\n');
            sb.Append(pad).Append("  },\n");
            if (rule.Observations != null)
            {
                sb.Append(pad).Append("  \"observe\": [").Append(string.Join(", ", rule.Observations.Select(Observation))).Append("],\n");
            }

            if (rule.Storage.Count != 0)
            {
                var layouts = rule.Storage.OrderBy(t => t.Owner, StringComparer.Ordinal).Select(t =>
                    "{\"owner\": " + Quote(t.Owner) + ", \"fields\": {" +
                    string.Join(", ", t.Fields.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => Quote(f.Key) + ": " + Quote(f.Value))) + "}}");
                sb.Append(pad).Append("  \"storage\": [").Append(string.Join(", ", layouts)).Append("],\n");
            }

            sb.Append(pad).Append("  \"requires\": ");
            if (rule.Requires is null)
            {
                sb.Append("null");
            }
            else
            {
                WriteExpr(sb, rule.Requires, rule.Observed);
            }

            sb.Append(",\n");
            sb.Append(pad).Append("  \"ensures\": ");
            WriteExpr(sb, rule.Ensures, rule.Observed);
            if (rule.Throws.Count > 0)
            {
                sb.Append(",\n").Append(pad).Append("  \"throws\": [");
                for (var i = 0; i < rule.Throws.Count; i++)
                {
                    sb.Append(i == 0 ? "" : ", ").Append("{\"exception\": ").Append(Quote(rule.Throws[i].Exception)).Append(", \"when\": ");
                    WriteExpr(sb, rule.Throws[i].Condition, rule.Observed);
                    sb.Append('}');
                }

                sb.Append(']');
            }

            sb.Append('\n').Append(pad).Append('}');
        }

        /// <summary>An observation: kind, type and one or two places; for two arrays also what makes two entries the same.</summary>
        private static string Observation(IrObservation o)
            => "{\"o\": " + Quote(o.Kind.ToString().ToLowerInvariant()) + ", \"t\": " + Quote((o.IsTextNumber ? IrType.Int64 : o.Type).ToString()) + ", \"p\": ["
                + string.Join(", ", o.Places.Select(p => "{\"root\": " + (p.Root == IrPlace.ResultRoot ? "\"result\"" : p.Root.ToString(System.Globalization.CultureInfo.InvariantCulture))
                    + ", \"fields\": [" + string.Join(", ", p.Fields.Select(f => Quote(f.ToString()))) + "], \"old\": " + (p.Old ? "true" : "false") + "}")) + "]" + (o.Text is null ? "" : ", \"joined\": " + Joined(o.Text)) + Key(o.Key) + Entries(o) + Below(o) + "}";

        /// <summary>A joined text: a place by its position in <c>p</c>, in an object if a number is there, a text of the rule or null, or a list of the two that are joined.</summary>
        private static string Joined(IrJoined text)
        {
            var at = 0;
            string Part(IrJoined t) => t.Left != null ? "[" + Part(t.Left) + ", " + Part(t.Right!) + "]" : t.IsLiteral ? t.Text is null ? "null" : Quote(t.Text) : (t.IsNumber ? "{\"decimal\": " : "") + (at++).ToString(System.Globalization.CultureInfo.InvariantCulture) + (t.IsNumber ? "}" : "");
            return Part(text);
        }

        /// <summary>The key: whether it is a text, and the constant unless it is the last place in <c>p</c>.</summary>
        private static string Key(IrKey? key)
        {
            if (key is null)
            {
                return "";
            }

            var sb = new StringBuilder(", \"text\": " + (key.IsText ? "true" : "false"));
            if (key.Constant != null)
            {
                sb.Append(", \"key\": ");
                WriteExpr(sb, key.Constant);
            }

            return sb.ToString();
        }

        /// <summary>An entry at a computed position: the fields behind it, and whether it is asked for null. The second place in <c>p</c> is the position.</summary>
        private static string Below(IrObservation o)
            => o.Kind != IrObservationKind.Entry ? "" : ", \"below\": [" + string.Join(", ", o.Below.Select(f => Quote(f.ToString()))) + "], \"null\": " + (o.AsksForNull ? "true" : "false");

        /// <summary>A comparison of entries. A third place in <c>p</c> is the number of entries that count (<see cref="IrObservation.UpTo"/>).</summary>
        private static string Entries(IrObservation o)
        {
            if (o.Equal is null)
            {
                return "";
            }

            var sb = new StringBuilder((o.AnyOrder ? ", \"anyOrder\": true" : "") + ", \"observe\": [" + string.Join(", ", o.Entries.Select(Observation)) + "], \"equal\": ");
            WriteExpr(sb, o.Equal, o.Entries);
            return sb.ToString();
        }

        /// <summary>An expression that names no text of a caller, on one line.</summary>
        public static void WriteExpr(StringBuilder sb, IrExpr e) => WriteExpr(sb, e, []);

        /// <summary>An expression on one line. Keys: k, t, then node-specific.</summary>
        /// <param name="observed">What the arguments stand for.</param>
        /// <param name="isText">Whether the expression is compared with the number of a text and so is one, also where it is the constant 0 of a text that is null.</param>
        private static void WriteExpr(StringBuilder sb, IrExpr e, IReadOnlyList<IrObservation> observed, bool isText = false)
        {
            isText |= IsText(e, observed);
            sb.Append("{\"k\": ").Append(Quote(KindName(e.Kind))).Append(", \"t\": ").Append(Quote((isText ? IrType.Int64 : e.Type).ToString()));
            switch (e.Kind)
            {
                case IrKind.Const:
                    sb.Append(", \"v\": ").Append(Quote(e.Text is null ? e.Value! : IrText.Recorded(e.Text).ToString(System.Globalization.CultureInfo.InvariantCulture)));
                    if (e.Text != null)
                    {
                        sb.Append(", \"text\": ").Append(Quote(e.Text));
                    }

                    break;
                case IrKind.Param:
                    sb.Append(", \"i\": ").Append(e.Index.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    break;
                case IrKind.Result:
                    break;
                case IrKind.Unary:
                case IrKind.Binary:
                    sb.Append(", \"op\": ").Append(Quote(OpName(e.Op)));
                    if (e.Op == IrOp.Add || e.Op == IrOp.Sub || e.Op == IrOp.Mul || e.Op == IrOp.Neg)
                    {
                        sb.Append(", \"checked\": ").Append(e.Checked ? "true" : "false");
                    }

                    WriteChildren(sb, e, observed, isText);
                    break;
                case IrKind.Cond:
                case IrKind.Widen:
                case IrKind.WidenUn:
                case IrKind.WidenBig:
                case IrKind.WidenDec:
                    WriteChildren(sb, e, observed, isText);
                    break;
            }

            sb.Append('}');
        }

        private static bool IsText(IrExpr e, IReadOnlyList<IrObservation> observed)
            => e.Text != null || (e.Kind == IrKind.Param && e.Index < observed.Count && observed[e.Index].IsTextNumber) || (e.Kind == IrKind.Cond && e.Children.Skip(1).Any(c => IsText(c, observed)));

        private static void WriteChildren(StringBuilder sb, IrExpr e, IReadOnlyList<IrObservation> observed, bool isText)
        {
            isText = e.Kind == IrKind.Cond ? isText : e.Kind == IrKind.Binary && e.Children.Any(c => IsText(c, observed));
            sb.Append(", \"a\": [");
            for (var i = 0; i < e.Children.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(", ");
                }

                WriteExpr(sb, e.Children[i], observed, isText && !(e.Kind == IrKind.Cond && i == 0));
            }

            sb.Append(']');
        }

        public static string KindName(IrKind kind) => kind.ToString().ToLowerInvariant();

        public static string OpName(IrOp op) => op.ToString().ToLowerInvariant();

        public static string Quote(string s)
        {
            var sb = new StringBuilder(s.Length + 2);
            sb.Append('"');
            foreach (var c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20 || c > 0x7e)
                        {
                            sb.Append("\\u").Append(((int)c).ToString("x4", System.Globalization.CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(c);
                        }

                        break;
                }
            }

            sb.Append('"');
            return sb.ToString();
        }
    }
}
