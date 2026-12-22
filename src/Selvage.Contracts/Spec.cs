using System;
using System.Diagnostics;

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
        public static void Requires(bool condition)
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
    }
}
