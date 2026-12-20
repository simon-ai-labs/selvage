using System;

namespace Sizzle.Contracts
{
    /// <summary>
    /// Erklaert eine Pflichtregel direkt an der Methode. Ohne <see cref="Statement"/> ist die Regel
    /// ein Vertrag aus <see cref="RequiresAttribute"/> und <see cref="EnsuresAttribute"/>. Mit
    /// <see cref="Statement"/> verweist sie auf eine geschuetzte Lean-Definition.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
    public sealed class RuleAttribute : Attribute
    {
        /// <param name="id">Regel-ID, zum Beispiel <c>I01</c>.</param>
        public RuleAttribute(string id) => Id = id;

        /// <summary>Regel-ID.</summary>
        public string Id { get; }

        /// <summary>Kurze fachliche Beschreibung fuer Berichte.</summary>
        public string? Title { get; set; }

        /// <summary>Fachlich verantwortliche Stelle.</summary>
        public string? Owner { get; set; }

        /// <summary>
        /// Lean-Satz, der die Regel beweist. Ohne Angabe gilt die Konvention
        /// <c>&lt;Assembly&gt;.&lt;Methode&gt;.obligation</c>.
        /// </summary>
        public string? Proof { get; set; }

        /// <summary>Voll qualifizierte Lean-Definition unter <c>Spec.*</c> statt eines Vertrags.</summary>
        public string? Statement { get; set; }

        /// <summary>Nachweisebene: <c>Cil</c> (Standard) oder <c>CilRefinement</c>.</summary>
        public string? Level { get; set; }

        /// <summary>Version der Regel; erhoehen, wenn sich ihre Bedeutung aendert.</summary>
        public int Version { get; set; } = 1;
    }

    /// <summary>
    /// Vorbedingung als C#-Ausdruck ueber die Parameter der Methode, zum Beispiel
    /// <c>"total &gt;= 0 &amp;&amp; paid &gt;= 0"</c>. Fehlt sie, gilt die Regel fuer alle Eingaben.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    public sealed class RequiresAttribute : Attribute
    {
        /// <param name="condition">Boolescher C#-Ausdruck ueber die Parameter.</param>
        public RequiresAttribute(string condition) => Condition = condition;

        /// <summary>Der Ausdruck.</summary>
        public string Condition { get; }
    }

    /// <summary>
    /// Nachbedingung als C#-Ausdruck ueber die Parameter und <c>result</c>, zum Beispiel
    /// <c>"result == checked(amount - discount)"</c>.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    public sealed class EnsuresAttribute : Attribute
    {
        /// <param name="condition">Boolescher C#-Ausdruck ueber die Parameter und <c>result</c>.</param>
        public EnsuresAttribute(string condition) => Condition = condition;

        /// <summary>Der Ausdruck.</summary>
        public string Condition { get; }
    }

    /// <summary>
    /// Ein Fachfall: Argumente und erwarteter Rueckgabewert. Der Pruefer fuehrt ihn an der gebauten
    /// DLL aus. Ein abweichender Wert widerlegt die Regel; ein bestaetigter Fall beweist nichts.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
    public sealed class ExampleAttribute : Attribute
    {
        /// <param name="arguments">Argumente in der Reihenfolge der Parameter.</param>
        public ExampleAttribute(params object[] arguments) => Arguments = arguments;

        /// <summary>Die Argumente.</summary>
        public object[] Arguments { get; }

        /// <summary>Erwarteter Rueckgabewert.</summary>
        public object? Returns { get; set; }

        /// <summary>Regel, zu der der Fall gehoert. Ohne Angabe gilt er fuer jede Regel der Methode.</summary>
        public string? Rule { get; set; }

        /// <summary>Erlaeuterung fuer Berichte.</summary>
        public string? Note { get; set; }
    }
}
