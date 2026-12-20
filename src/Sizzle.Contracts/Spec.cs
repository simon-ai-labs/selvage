using System;
using System.Diagnostics;

namespace Sizzle
{
    /// <summary>
    /// Markiert eine Methode, die Sizzle beim Build beweist. Die Regel steht als
    /// <see cref="Spec.Requires"/> und <see cref="Spec.Ensures{T}"/> am Anfang des Methodenrumpfs.
    /// </summary>
    // Bedingt: der Compiler prueft das Attribut, schreibt es aber nicht in die DLL. Die ausgelieferte
    // Assembly verweist deshalb nicht auf Sizzle.Contracts.
    [System.Diagnostics.Conditional("SIZZLE_SPEC_CALLS")]
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    public sealed class VerifyAttribute : Attribute
    {
    }

    /// <summary>
    /// Erklaert eine mit <see cref="VerifyAttribute"/> markierte Methode <c>int Decide(int state, int action)</c>
    /// zum Uebergang eines endlichen Ablaufs: Zustaende 0 bis StateCount-1, Aktionen 0 bis ActionCount-1.
    /// </summary>
    // Bedingt: der Compiler prueft das Attribut, schreibt es aber nicht in die DLL. Die ausgelieferte
    // Assembly verweist deshalb nicht auf Sizzle.Contracts.
    [System.Diagnostics.Conditional("SIZZLE_SPEC_CALLS")]
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    public sealed class TransitionAttribute : Attribute
    {
        public int InitialState { get; set; }

        public int StateCount { get; set; }

        public int ActionCount { get; set; }
    }

    /// <summary>
    /// Die Regel einer mit <see cref="VerifyAttribute"/> markierten Methode. Die Aufrufe sind bedingt
    /// und werden nicht uebersetzt: die gebaute DLL enthaelt weder den Aufruf noch die Ausdruecke.
    /// Sizzle liest sie aus dem Quelltext.
    /// </summary>
    public static class Spec
    {
        /// <summary>Vorbedingung: fuer diese Eingaben gilt die Zusage.</summary>
        [Conditional("SIZZLE_SPEC_CALLS")]
        public static void Requires(bool condition)
        {
        }

        /// <summary>Nur mit [Transition]: welche Zustaende innerhalb der Grenzen gueltig sind.</summary>
        [Conditional("SIZZLE_SPEC_CALLS")]
        public static void State(Func<int, bool> valid)
        {
        }

        /// <summary>Nur mit [Transition]: der erwartete Folgewert fuer gueltige Paare aus Zustand und Aktion.</summary>
        [Conditional("SIZZLE_SPEC_CALLS")]
        public static void Step(int expected)
        {
        }

        /// <summary>Nachbedingung: der Lambda-Parameter steht fuer den Rueckgabewert.</summary>
        [Conditional("SIZZLE_SPEC_CALLS")]
        public static void Ensures<T>(Func<T, bool> condition)
        {
        }
    }
}
