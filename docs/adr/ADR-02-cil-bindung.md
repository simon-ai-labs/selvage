# ADR-02 · Nachweis an der DLL ueber LeanCIL, nur Profil net11-release

**Status:** angenommen (Pilot)

**Entscheidung.** Der Nachweis bezieht sich auf die kompilierte Methode. Sizzle verwendet dafuer
NethermindEth/LeanCIL an der Revision `c0e6d185186cccf398ba25e630d18fcc25e82624` mit Lean
`v4.35.0`. Der Werkzeugstand steht in `eng/toolchain.lock.json`; jeder Nachweis nennt ihn, und der
Abgleich lehnt Nachweise eines anderen Stands ab (SIZ4009).

**Befund.** LeanCIL nimmt an dieser Revision nur Release-Assemblies mit
`.NETCoreApp,Version=v11.0` an. Eine fuer `net10.0` gebaute DLL wird nicht extrahiert. Deshalb gibt
es genau ein Profil mit CIL-Nachweis: `net11-release`. Die Beispielbibliotheken werden zusaetzlich
fuer `net10.0` gebaut und getestet, erscheinen aber in keiner Freigabeliste.

**Folgen.**
- Der Pruefer braucht das .NET SDK 11 und laeuft unter Linux x64. Auf einem Entwicklungsrechner mit
  SDK 10 laufen Build, Analyzer und Tests, aber kein `verify`.
- Produktcode, der `net10.0` ausliefert, ist mit diesem Stand nicht abgedeckt. Das ist die
  wichtigste Einschraenkung des Piloten.
- LeanCIL ist ein Entwicklungsstand ohne veroeffentlichtes Paket; es wird aus der Revision lokal
  gebaut. Die Festlegung bindet deshalb die Revision, nicht die Paketversion.
- Die Huellendateien muessen im echten Beweisverzeichnis liegen (`proofs/SizzleGenerated/`,
  nicht versioniert), weil `leancil verify` ein aufgeloestes Lake-Projekt verlangt.
