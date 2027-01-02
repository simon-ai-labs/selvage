namespace Selvage
{
    /// <summary>
    /// Marks a method that Selvage proves during the build. The rule is written as
    /// <see cref="Spec.Requires"/> and <see cref="Spec.Ensures{T}"/> at the start of the method body.
    /// </summary>
    // Conditional: the compiler checks the attribute but does not write it into the DLL. The shipped
    // assembly therefore does not reference Selvage.Contracts.
    [System.Diagnostics.Conditional("SELVAGE_SPEC_CALLS")]
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor, AllowMultiple = false, Inherited = false)]
    public sealed class VerifyAttribute : Attribute
    {
    }

    /// <summary>
    /// Declares a method <c>int Decide(int state, int action)</c> marked with <see cref="VerifyAttribute"/>
    /// to be the transition of a finite process: states 0 to StateCount-1, actions 0 to ActionCount-1.
    /// </summary>
    // Conditional: the compiler checks the attribute but does not write it into the DLL. The shipped
    // assembly therefore does not reference Selvage.Contracts.
    [System.Diagnostics.Conditional("SELVAGE_SPEC_CALLS")]
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    public sealed class TransitionAttribute : Attribute
    {
        /// <summary>The state in which the process starts.</summary>
        public int InitialState { get; set; }

        /// <summary>How many states there are. They are numbered from 0.</summary>
        public int StateCount { get; set; }

        /// <summary>How many actions there are. They are numbered from 0.</summary>
        public int ActionCount { get; set; }
    }

    /// <summary>
    /// The rule of a method marked with <see cref="VerifyAttribute"/>. The calls are conditional
    /// and are not compiled: the built DLL contains neither the call nor the expressions.
    /// Selvage reads them from the source text.
    /// </summary>
    public static class Spec
    {
        /// <summary>Precondition: the guarantee holds for these inputs.</summary>
        [Conditional("SELVAGE_SPEC_CALLS")]
        public static void Requires([DoesNotReturnIf(false)] bool condition)
        {
        }

        /// <summary>Only with [Transition]: which states within the bounds are valid.</summary>
        [Conditional("SELVAGE_SPEC_CALLS")]
        public static void State(Func<int, bool> valid)
        {
        }

        /// <summary>Only with [Transition]: the expected successor value for valid pairs of state and action.</summary>
        [Conditional("SELVAGE_SPEC_CALLS")]
        public static void Step(int expected)
        {
        }

        /// <summary>Postcondition: the lambda parameter stands for the return value.</summary>
        [Conditional("SELVAGE_SPEC_CALLS")]
        public static void Ensures<T>(Func<T, bool> condition)
        {
        }

        /// <summary>Postcondition of a method without a return value.</summary>
        [Conditional("SELVAGE_SPEC_CALLS")]
        public static void Ensures(Func<bool> condition)
        {
        }

        /// <summary>
        /// If the condition holds before the call, the method throws exactly this exception, not one derived from it. For every other
        /// admitted input it returns and the postconditions apply. The conditions of different exceptions exclude each other.
        /// </summary>
        [Conditional("SELVAGE_SPEC_CALLS")]
        public static void Throws<TException>(bool condition) where TException : Exception
        {
        }

        /// <summary>
        /// What holds for every object of a sealed class, about its private fields. It stands in a private method of the class that has no
        /// parameters, returns nothing and contains nothing else. Selvage proves it for every constructor and every method that writes one of
        /// the fields, with or without [Verify]; the rules of the other methods can rely on it.
        /// </summary>
        [Conditional("SELVAGE_SPEC_CALLS")]
        public static void Always(bool condition)
        {
        }

        /// <summary>
        /// At the start of the body of a <c>for</c>, <c>while</c> or <c>do</c> loop: what holds every time the loop decides whether to go on, or,
        /// where nothing is decided before the body, every time the body starts. It helps the proof and is no part of the rule.
        /// </summary>
        [Conditional("SELVAGE_SPEC_CALLS")]
        public static void Invariant(Func<bool> condition)
        {
        }

        /// <summary>
        /// The same in a <c>foreach</c> over an array, a <c>List&lt;T&gt;</c> or an <c>IReadOnlyList&lt;T&gt;</c>. The parameter is the number of entries the loop has gone
        /// through: 0 before the first pass, and the number of all entries where the loop ends. That it lies between these two is known without being said.
        /// </summary>
        [Conditional("SELVAGE_SPEC_CALLS")]
        public static void Invariant(Func<int, bool> condition)
        {
        }

        /// <summary>
        /// Next to <see cref="Invariant(Func{bool})"/>: a number that every pass of the loop makes smaller and that is never negative there. It shows that the
        /// loop ends.
        /// </summary>
        [Conditional("SELVAGE_SPEC_CALLS")]
        public static void Decreases(Func<long> measure)
        {
        }

        /// <summary>
        /// The same in a <c>foreach</c>, with the number of entries the loop has gone through. It can be left out there: the number of entries that are left gets smaller with every pass.
        /// </summary>
        [Conditional("SELVAGE_SPEC_CALLS")]
        public static void Decreases(Func<int, long> measure)
        {
        }

        /// <summary>
        /// Only inside <c>Spec.Ensures</c>: the fields named in <paramref name="value"/> as they were before the
        /// call. Outside a clause it would be an ordinary call; Selvage reports it as an error there.
        /// </summary>
        public static T Old<T>(T value) => value;

        /// <summary>
        /// Only in Requires or Ensures. Compare the stored instance fields of two sealed objects
        /// recursively, including private fields. Two null references match. Use Old on either
        /// operand for its entry state. Two parameters that are arrays or lists (<c>List&lt;T&gt;</c>) match if both are null, or if they have the
        /// same length and matching entries at every position. This marker has no runtime implementation.
        /// </summary>
        public static bool SameValues<T>(T? left, T? right) where T : class
            => throw new InvalidOperationException("Spec.SameValues belongs in a Selvage contract.");

        /// <summary>
        /// Only in Requires or Ensures, for two parameters that are arrays or lists. They match if both are null, or
        /// if they have the same length and every entry occurs in both equally often, whatever the order. Entries are
        /// compared as by <see cref="SameValues{T}"/>. This marker has no runtime implementation.
        /// </summary>
        public static bool SameValuesInAnyOrder<T>(T? left, T? right) where T : class
            => throw new InvalidOperationException("Spec.SameValuesInAnyOrder belongs in a Selvage contract.");
    }
}

#if NETSTANDARD
namespace System.Diagnostics.CodeAnalysis
{
    /// <summary>
    /// Tells the compiler that a condition holds after the call, so that it does not warn about a parameter the
    /// precondition says is not null. The compiler knows the attribute by its name.
    /// </summary>
    [AttributeUsage(AttributeTargets.Parameter)]
    internal sealed class DoesNotReturnIfAttribute : Attribute
    {
        public DoesNotReturnIfAttribute(bool parameterValue) => ParameterValue = parameterValue;

        public bool ParameterValue { get; }
    }
}
#endif
