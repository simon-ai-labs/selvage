using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

namespace Selvage
{
    /// <summary>
    /// Marks a method that Selvage proves during the build. The rule is written as
    /// <see cref="Spec.Requires"/> and <see cref="Spec.Ensures{T}"/> at the start of the method body.
    /// </summary>
    // Conditional: the compiler checks the attribute but does not write it into the DLL. The shipped
    // assembly therefore does not reference Selvage.Contracts.
    [System.Diagnostics.Conditional("SELVAGE_SPEC_CALLS")]
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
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
        public int InitialState { get; set; }

        public int StateCount { get; set; }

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
