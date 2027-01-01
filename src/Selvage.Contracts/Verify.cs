// The older form of a rule, which is never proven. Its members repeat themselves for each number of parameters, so not each one has a description.
#pragma warning disable CS1591

namespace Selvage.Contracts
{
    /// <summary>
    /// Entry point of the contract surface (LS-11), for a contract project of its own. A rule written this way can be bound
    /// and searched for a counterexample, but it is never proven: a rule to be proven belongs in the method, with <c>[Verify]</c>.
    /// In a project whose methods carry <c>[Verify]</c>, and in one that the build verifies, it is an error (SEL1017).
    /// <code>
    /// Verify.For&lt;long, long, long&gt;(Amounts.Outstanding)
    ///     .Rule("I01")
    ///     .Requires((total, paid) =&gt; total &gt;= 0L &amp;&amp; paid &gt;= 0L)
    ///     .Ensures((total, paid, result) =&gt; result &gt;= 0L);
    /// </code>
    /// The binder reads the resolved operations of the contract project. It never executes this
    /// program to obtain rules. The runtime objects exist so that the
    /// C# compiler checks the method reference and predicate types: renaming the target method
    /// or changing its signature is a compiler error in the contract project.
    /// </summary>
    public static class Verify
    {
        /// <summary>Binds a static method with one parameter via its method group.</summary>
        public static MethodTarget<T1, TResult> For<T1, TResult>(Func<T1, TResult> method)
            => new MethodTarget<T1, TResult>(method ?? throw new ArgumentNullException(nameof(method)));

        /// <summary>Binds a static method with two parameters via its method group.</summary>
        public static MethodTarget<T1, T2, TResult> For<T1, T2, TResult>(Func<T1, T2, TResult> method)
            => new MethodTarget<T1, T2, TResult>(method ?? throw new ArgumentNullException(nameof(method)));

        /// <summary>Binds a static method with three parameters via its method group.</summary>
        public static MethodTarget<T1, T2, T3, TResult> For<T1, T2, T3, TResult>(Func<T1, T2, T3, TResult> method)
            => new MethodTarget<T1, T2, T3, TResult>(method ?? throw new ArgumentNullException(nameof(method)));

        public static MethodTarget<T1, T2, T3, T4, TResult> For<T1, T2, T3, T4, TResult>(Func<T1, T2, T3, T4, TResult> method)
            => new MethodTarget<T1, T2, T3, T4, TResult>(method ?? throw new ArgumentNullException(nameof(method)));

        public static MethodTarget<T1, T2, T3, T4, T5, TResult> For<T1, T2, T3, T4, T5, TResult>(Func<T1, T2, T3, T4, T5, TResult> method)
            => new MethodTarget<T1, T2, T3, T4, T5, TResult>(method ?? throw new ArgumentNullException(nameof(method)));
    }

    /// <summary>A declared rule: stable identifier, target method, precondition and postcondition.</summary>
    public interface IRule
    {
        /// <summary>Stable rule ID, for example <c>I01</c>.</summary>
        string Id { get; }

        /// <summary>The bound target method.</summary>
        Delegate Target { get; }

        /// <summary>Precondition over the parameters, or <c>null</c> for <c>true</c>.</summary>
        LambdaExpression? Precondition { get; }

        /// <summary>Postcondition over parameters and result, or <c>null</c> while it is missing.</summary>
        LambdaExpression? Postcondition { get; }
    }

    public sealed class MethodTarget<T1, TResult>
    {
        private readonly Func<T1, TResult> _method;
        internal MethodTarget(Func<T1, TResult> method) => _method = method;

        /// <summary>Assigns the stable rule ID. It must be a string literal.</summary>
        public RuleBuilder<T1, TResult> Rule(string id) => new RuleBuilder<T1, TResult>(RuleId.Validate(id), _method, null, null);
    }

    public sealed class MethodTarget<T1, T2, TResult>
    {
        private readonly Func<T1, T2, TResult> _method;
        internal MethodTarget(Func<T1, T2, TResult> method) => _method = method;

        /// <summary>Assigns the stable rule ID. It must be a string literal.</summary>
        public RuleBuilder<T1, T2, TResult> Rule(string id) => new RuleBuilder<T1, T2, TResult>(RuleId.Validate(id), _method, null, null);
    }

    public sealed class MethodTarget<T1, T2, T3, TResult>
    {
        private readonly Func<T1, T2, T3, TResult> _method;
        internal MethodTarget(Func<T1, T2, T3, TResult> method) => _method = method;

        /// <summary>Assigns the stable rule ID. It must be a string literal.</summary>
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

        /// <summary>Precondition over the inputs. At most once per rule.</summary>
        public RuleBuilder<T1, TResult> Requires(Expression<Func<T1, bool>> precondition)
            => new RuleBuilder<T1, TResult>(Id, (Func<T1, TResult>)Target, RuleId.Once(Precondition, precondition, nameof(Requires)), Postcondition);

        /// <summary>Postcondition over inputs and result. Exactly once per rule.</summary>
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

        /// <summary>Precondition over the inputs. At most once per rule.</summary>
        public RuleBuilder<T1, T2, TResult> Requires(Expression<Func<T1, T2, bool>> precondition)
            => new RuleBuilder<T1, T2, TResult>(Id, (Func<T1, T2, TResult>)Target, RuleId.Once(Precondition, precondition, nameof(Requires)), Postcondition);

        /// <summary>Postcondition over inputs and result. Exactly once per rule.</summary>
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

        /// <summary>Precondition over the inputs. At most once per rule.</summary>
        public RuleBuilder<T1, T2, T3, TResult> Requires(Expression<Func<T1, T2, T3, bool>> precondition)
            => new RuleBuilder<T1, T2, T3, TResult>(Id, (Func<T1, T2, T3, TResult>)Target, RuleId.Once(Precondition, precondition, nameof(Requires)), Postcondition);

        /// <summary>Postcondition over inputs and result. Exactly once per rule.</summary>
        public RuleBuilder<T1, T2, T3, TResult> Ensures(Expression<Func<T1, T2, T3, TResult, bool>> postcondition)
            => new RuleBuilder<T1, T2, T3, TResult>(Id, (Func<T1, T2, T3, TResult>)Target, Precondition, RuleId.Once(Postcondition, postcondition, nameof(Ensures)));
    }

    /// <summary>Shape of rule IDs: one uppercase letter, then uppercase letters or digits, at most 16 characters.</summary>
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
        /// <summary>Checks the shape of a rule ID without throwing.</summary>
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
            => IsValid(id) ? id : throw new ArgumentException("Rule ID must match the pattern [A-Z][A-Z0-9]{0,15}.", nameof(id));

        internal static LambdaExpression Once(LambdaExpression? existing, LambdaExpression value, string clause)
        {
            if (value is null)
            {
                throw new ArgumentNullException(clause);
            }

            return existing is null ? value : throw new InvalidOperationException(clause + " may be specified only once per rule.");
        }
    }
}
