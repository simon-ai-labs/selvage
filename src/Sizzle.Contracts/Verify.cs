using System;
using System.Linq.Expressions;

namespace Sizzle.Contracts
{
    /// <summary>
    /// Einstieg in die Vertragsoberflaeche (LS-11).
    /// <code>
    /// Verify.For&lt;long, long, long&gt;(Amounts.Outstanding)
    ///     .Rule("I01")
    ///     .Requires((total, paid) =&gt; total &gt;= 0L &amp;&amp; paid &gt;= 0L)
    ///     .Ensures((total, paid, result) =&gt; result &gt;= 0L);
    /// </code>
    /// Der Binder liest die aufgeloesten Operationen des Vertragsprojekts. Er fuehrt dieses
    /// Programm niemals aus, um Regeln zu gewinnen. Die Laufzeitobjekte existieren, damit der
    /// C#-Compiler Methodenbezug und Praedikattypen prueft: eine Umbenennung der Zielmethode
    /// oder eine geaenderte Signatur ist ein Compilerfehler im Vertragsprojekt.
    /// </summary>
    public static class Verify
    {
        /// <summary>Bindet eine statische Methode mit einem Parameter ueber ihre Methodengruppe.</summary>
        public static MethodTarget<T1, TResult> For<T1, TResult>(Func<T1, TResult> method)
            => new MethodTarget<T1, TResult>(method ?? throw new ArgumentNullException(nameof(method)));

        /// <summary>Bindet eine statische Methode mit zwei Parametern ueber ihre Methodengruppe.</summary>
        public static MethodTarget<T1, T2, TResult> For<T1, T2, TResult>(Func<T1, T2, TResult> method)
            => new MethodTarget<T1, T2, TResult>(method ?? throw new ArgumentNullException(nameof(method)));

        /// <summary>Bindet eine statische Methode mit drei Parametern ueber ihre Methodengruppe.</summary>
        public static MethodTarget<T1, T2, T3, TResult> For<T1, T2, T3, TResult>(Func<T1, T2, T3, TResult> method)
            => new MethodTarget<T1, T2, T3, TResult>(method ?? throw new ArgumentNullException(nameof(method)));

        public static MethodTarget<T1, T2, T3, T4, TResult> For<T1, T2, T3, T4, TResult>(Func<T1, T2, T3, T4, TResult> method)
            => new MethodTarget<T1, T2, T3, T4, TResult>(method ?? throw new ArgumentNullException(nameof(method)));

        public static MethodTarget<T1, T2, T3, T4, T5, TResult> For<T1, T2, T3, T4, T5, TResult>(Func<T1, T2, T3, T4, T5, TResult> method)
            => new MethodTarget<T1, T2, T3, T4, T5, TResult>(method ?? throw new ArgumentNullException(nameof(method)));
    }

    /// <summary>Eine deklarierte Regel: stabile Kennung, Zielmethode, Vor- und Nachbedingung.</summary>
    public interface IRule
    {
        /// <summary>Stabile Regel-ID, zum Beispiel <c>I01</c>.</summary>
        string Id { get; }

        /// <summary>Die gebundene Zielmethode.</summary>
        Delegate Target { get; }

        /// <summary>Vorbedingung ueber die Parameter oder <c>null</c> fuer <c>true</c>.</summary>
        LambdaExpression? Precondition { get; }

        /// <summary>Nachbedingung ueber Parameter und Ergebnis oder <c>null</c>, solange sie fehlt.</summary>
        LambdaExpression? Postcondition { get; }
    }

    public sealed class MethodTarget<T1, TResult>
    {
        private readonly Func<T1, TResult> _method;
        internal MethodTarget(Func<T1, TResult> method) => _method = method;

        /// <summary>Vergibt die stabile Regel-ID. Sie muss ein Zeichenkettenliteral sein.</summary>
        public RuleBuilder<T1, TResult> Rule(string id) => new RuleBuilder<T1, TResult>(RuleId.Validate(id), _method, null, null);
    }

    public sealed class MethodTarget<T1, T2, TResult>
    {
        private readonly Func<T1, T2, TResult> _method;
        internal MethodTarget(Func<T1, T2, TResult> method) => _method = method;

        /// <summary>Vergibt die stabile Regel-ID. Sie muss ein Zeichenkettenliteral sein.</summary>
        public RuleBuilder<T1, T2, TResult> Rule(string id) => new RuleBuilder<T1, T2, TResult>(RuleId.Validate(id), _method, null, null);
    }

    public sealed class MethodTarget<T1, T2, T3, TResult>
    {
        private readonly Func<T1, T2, T3, TResult> _method;
        internal MethodTarget(Func<T1, T2, T3, TResult> method) => _method = method;

        /// <summary>Vergibt die stabile Regel-ID. Sie muss ein Zeichenkettenliteral sein.</summary>
        public RuleBuilder<T1, T2, T3, TResult> Rule(string id) => new RuleBuilder<T1, T2, T3, TResult>(RuleId.Validate(id), _method, null, null);
    }

    public sealed class RuleBuilder<T1, TResult> : IRule
    {
        internal RuleBuilder(string id, Func<T1, TResult> target, LambdaExpression? pre, LambdaExpression? post)
        {
            Id = id; Target = target; Precondition = pre; Postcondition = post;
        }

        public string Id { get; }
        public Delegate Target { get; }
        public LambdaExpression? Precondition { get; }
        public LambdaExpression? Postcondition { get; }

        /// <summary>Vorbedingung ueber die Eingaben. Hoechstens einmal pro Regel.</summary>
        public RuleBuilder<T1, TResult> Requires(Expression<Func<T1, bool>> precondition)
            => new RuleBuilder<T1, TResult>(Id, (Func<T1, TResult>)Target, RuleId.Once(Precondition, precondition, nameof(Requires)), Postcondition);

        /// <summary>Nachbedingung ueber Eingaben und Ergebnis. Genau einmal pro Regel.</summary>
        public RuleBuilder<T1, TResult> Ensures(Expression<Func<T1, TResult, bool>> postcondition)
            => new RuleBuilder<T1, TResult>(Id, (Func<T1, TResult>)Target, Precondition, RuleId.Once(Postcondition, postcondition, nameof(Ensures)));
    }

    public sealed class RuleBuilder<T1, T2, TResult> : IRule
    {
        internal RuleBuilder(string id, Func<T1, T2, TResult> target, LambdaExpression? pre, LambdaExpression? post)
        {
            Id = id; Target = target; Precondition = pre; Postcondition = post;
        }

        public string Id { get; }
        public Delegate Target { get; }
        public LambdaExpression? Precondition { get; }
        public LambdaExpression? Postcondition { get; }

        /// <summary>Vorbedingung ueber die Eingaben. Hoechstens einmal pro Regel.</summary>
        public RuleBuilder<T1, T2, TResult> Requires(Expression<Func<T1, T2, bool>> precondition)
            => new RuleBuilder<T1, T2, TResult>(Id, (Func<T1, T2, TResult>)Target, RuleId.Once(Precondition, precondition, nameof(Requires)), Postcondition);

        /// <summary>Nachbedingung ueber Eingaben und Ergebnis. Genau einmal pro Regel.</summary>
        public RuleBuilder<T1, T2, TResult> Ensures(Expression<Func<T1, T2, TResult, bool>> postcondition)
            => new RuleBuilder<T1, T2, TResult>(Id, (Func<T1, T2, TResult>)Target, Precondition, RuleId.Once(Postcondition, postcondition, nameof(Ensures)));
    }

    public sealed class RuleBuilder<T1, T2, T3, TResult> : IRule
    {
        internal RuleBuilder(string id, Func<T1, T2, T3, TResult> target, LambdaExpression? pre, LambdaExpression? post)
        {
            Id = id; Target = target; Precondition = pre; Postcondition = post;
        }

        public string Id { get; }
        public Delegate Target { get; }
        public LambdaExpression? Precondition { get; }
        public LambdaExpression? Postcondition { get; }

        /// <summary>Vorbedingung ueber die Eingaben. Hoechstens einmal pro Regel.</summary>
        public RuleBuilder<T1, T2, T3, TResult> Requires(Expression<Func<T1, T2, T3, bool>> precondition)
            => new RuleBuilder<T1, T2, T3, TResult>(Id, (Func<T1, T2, T3, TResult>)Target, RuleId.Once(Precondition, precondition, nameof(Requires)), Postcondition);

        /// <summary>Nachbedingung ueber Eingaben und Ergebnis. Genau einmal pro Regel.</summary>
        public RuleBuilder<T1, T2, T3, TResult> Ensures(Expression<Func<T1, T2, T3, TResult, bool>> postcondition)
            => new RuleBuilder<T1, T2, T3, TResult>(Id, (Func<T1, T2, T3, TResult>)Target, Precondition, RuleId.Once(Postcondition, postcondition, nameof(Ensures)));
    }

    /// <summary>Form der Regel-IDs: ein Grossbuchstabe, dann Grossbuchstaben oder Ziffern, hoechstens 16 Zeichen.</summary>
    public sealed class MethodTarget<T1, T2, T3, T4, TResult>
    {
        private readonly Func<T1, T2, T3, T4, TResult> _method;
        internal MethodTarget(Func<T1, T2, T3, T4, TResult> method) => _method = method;

        public RuleBuilder<T1, T2, T3, T4, TResult> Rule(string id) => new RuleBuilder<T1, T2, T3, T4, TResult>(RuleId.Validate(id), _method, null, null);
    }

    public sealed class RuleBuilder<T1, T2, T3, T4, TResult> : IRule
    {
        internal RuleBuilder(string id, Func<T1, T2, T3, T4, TResult> target, LambdaExpression? pre, LambdaExpression? post)
        {
            Id = id; Target = target; Precondition = pre; Postcondition = post;
        }

        public string Id { get; }
        public Delegate Target { get; }
        public LambdaExpression? Precondition { get; }
        public LambdaExpression? Postcondition { get; }

        public RuleBuilder<T1, T2, T3, T4, TResult> Requires(Expression<Func<T1, T2, T3, T4, bool>> precondition)
            => new RuleBuilder<T1, T2, T3, T4, TResult>(Id, (Func<T1, T2, T3, T4, TResult>)Target, RuleId.Once(Precondition, precondition, nameof(Requires)), Postcondition);

        public RuleBuilder<T1, T2, T3, T4, TResult> Ensures(Expression<Func<T1, T2, T3, T4, TResult, bool>> postcondition)
            => new RuleBuilder<T1, T2, T3, T4, TResult>(Id, (Func<T1, T2, T3, T4, TResult>)Target, Precondition, RuleId.Once(Postcondition, postcondition, nameof(Ensures)));
    }

    public sealed class MethodTarget<T1, T2, T3, T4, T5, TResult>
    {
        private readonly Func<T1, T2, T3, T4, T5, TResult> _method;
        internal MethodTarget(Func<T1, T2, T3, T4, T5, TResult> method) => _method = method;

        public RuleBuilder<T1, T2, T3, T4, T5, TResult> Rule(string id) => new RuleBuilder<T1, T2, T3, T4, T5, TResult>(RuleId.Validate(id), _method, null, null);
    }

    public sealed class RuleBuilder<T1, T2, T3, T4, T5, TResult> : IRule
    {
        internal RuleBuilder(string id, Func<T1, T2, T3, T4, T5, TResult> target, LambdaExpression? pre, LambdaExpression? post)
        {
            Id = id; Target = target; Precondition = pre; Postcondition = post;
        }

        public string Id { get; }
        public Delegate Target { get; }
        public LambdaExpression? Precondition { get; }
        public LambdaExpression? Postcondition { get; }

        public RuleBuilder<T1, T2, T3, T4, T5, TResult> Requires(Expression<Func<T1, T2, T3, T4, T5, bool>> precondition)
            => new RuleBuilder<T1, T2, T3, T4, T5, TResult>(Id, (Func<T1, T2, T3, T4, T5, TResult>)Target, RuleId.Once(Precondition, precondition, nameof(Requires)), Postcondition);

        public RuleBuilder<T1, T2, T3, T4, T5, TResult> Ensures(Expression<Func<T1, T2, T3, T4, T5, TResult, bool>> postcondition)
            => new RuleBuilder<T1, T2, T3, T4, T5, TResult>(Id, (Func<T1, T2, T3, T4, T5, TResult>)Target, Precondition, RuleId.Once(Postcondition, postcondition, nameof(Ensures)));
    }

    public static class RuleId
    {
        /// <summary>Prueft die Form einer Regel-ID ohne Ausnahme.</summary>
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

        internal static string Validate(string id)
            => IsValid(id) ? id : throw new ArgumentException("Regel-ID muss dem Muster [A-Z][A-Z0-9]{0,15} entsprechen.", nameof(id));

        internal static LambdaExpression Once(LambdaExpression? existing, LambdaExpression value, string clause)
        {
            if (value is null)
            {
                throw new ArgumentNullException(clause);
            }

            return existing is null ? value : throw new InvalidOperationException(clause + " darf pro Regel nur einmal angegeben werden.");
        }
    }
}
