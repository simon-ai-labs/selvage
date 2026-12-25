using Selvage.Backend.Lean;

namespace Selvage.Tests;

/// <summary>Which type converts to which without a cast (ADR-14): the question a call of <c>SequenceEqual</c> asks the runtime.</summary>
[TestClass]
public sealed class ProgramTypesTests
{
    private readonly ProgramTypes _types = new();

    private int Class(int token, params int[] from)
    {
        var type = _types.Of(token, true);
        _types.Derives(type, from, true, false);
        return type;
    }

    private int Is(string name, params int[] arguments) => _types.Of("System.Collections.Generic." + name + "`1", arguments);

    [TestMethod]
    public void NumbersAreOnePerType()
    {
        var number = _types.Of("System.Int32", false);
        Assert.AreEqual(number, _types.Of("System.Int32", false));
        Assert.AreNotEqual(number, _types.Of("System.Int32", true), "A name of another kind of type.");
        Assert.AreEqual(_types.ArrayOf(number), _types.ArrayOf(number));
        Assert.AreEqual(number, _types.EntryOf(_types.ArrayOf(number)));
        Assert.AreEqual(0, _types.EntryOf(number));
        Assert.AreEqual(0, _types.EntryOf(0));
        Assert.AreEqual(0, _types.ArrayOf(0), "An array of what is not known.");
        Assert.AreEqual(0, _types.Of(0, [number]));
        var row = _types.Of(0x02000002, true);
        Assert.AreEqual(row, _types.OfClass(0x02000002));
        Assert.AreEqual(0, _types.OfClass(0x02000003));
        Assert.AreEqual(0x02000002, _types.TokenOf(row));
        Assert.AreEqual(0, _types.TokenOf(_types.Of(row, [number])), "A generic type with its arguments is not the one of the token.");
        Assert.AreEqual(Is("List", row), _types.Of(_types.Of(ProgramTypes.List, true), [row]));
    }

    [TestMethod]
    public void AnArrayConvertsToItsInterfacesAndToThoseOfTheBaseClass()
    {
        var key = _types.Of(0x02000001, true);
        var one = Class(0x02000002, _types.Object, key);
        var derived = Class(0x02000003, one);
        var other = Class(0x02000004, _types.Object);
        var array = _types.ArrayOf(derived);
        foreach (var entry in new[] { derived, one, key, _types.Object })
        {
            foreach (var name in new[] { "IEnumerable", "ICollection", "IList", "IReadOnlyCollection", "IReadOnlyList" })
            {
                Assert.IsTrue(_types.Converts(array, Is(name, entry)), name);
                Assert.IsFalse(_types.Converts(Is(name, entry), array), name);
            }

            Assert.IsTrue(_types.Converts(array, _types.ArrayOf(entry)));
            Assert.IsTrue(_types.Converts(_types.ArrayOf(array), _types.ArrayOf(_types.ArrayOf(entry))));
        }

        Assert.IsTrue(_types.Converts(array, _types.Object));
        Assert.IsFalse(_types.Converts(_types.ArrayOf(one), array));
        Assert.IsFalse(_types.Converts(array, _types.ArrayOf(other)));
        Assert.IsFalse(_types.Converts(array, Is("IEnumerable", other)));
        Assert.IsFalse(_types.Converts(array, Is("List", derived)));
        Assert.IsFalse(_types.Converts(array, 0));
        Assert.IsFalse(_types.Converts(0, array));
    }

    [TestMethod]
    public void NumbersConvertToNothingElse()
    {
        var number = _types.Of("System.Int32", false);
        var tone = _types.Of(0x02000002, false);
        _types.Derives(tone, [_types.Of("System.Enum", true)], false, false);
        Assert.IsFalse(_types.Converts(number, _types.Object), "Only after boxing.");
        Assert.IsFalse(_types.Converts(_types.ArrayOf(number), _types.ArrayOf(_types.Object)));
        Assert.IsFalse(_types.Converts(_types.ArrayOf(tone), _types.ArrayOf(number)));
        Assert.IsTrue(_types.Converts(_types.ArrayOf(tone), Is("IReadOnlyList", tone)));
    }

    [TestMethod]
    public void ListsAndInterfacesConvertOnlyWhereTheirArgumentsMay()
    {
        var one = Class(0x02000002, _types.Object);
        var derived = Class(0x02000003, one);
        Assert.IsTrue(_types.Converts(Is("List", derived), Is("IList", derived)));
        Assert.IsTrue(_types.Converts(Is("List", derived), Is("IReadOnlyList", one)));
        Assert.IsTrue(_types.Converts(Is("IList", derived), Is("IEnumerable", one)));
        Assert.IsFalse(_types.Converts(Is("List", derived), Is("List", one)));
        Assert.IsFalse(_types.Converts(Is("List", derived), Is("IList", one)));
        Assert.IsFalse(_types.Converts(Is("IList", derived), Is("IReadOnlyCollection", derived)), "IList does not have it.");
        Assert.IsTrue(_types.Converts(Is("IEqualityComparer", one), Is("IEqualityComparer", derived)));
        Assert.IsTrue(_types.Converts(Is("EqualityComparer", one), Is("IEqualityComparer", derived)));
        Assert.IsFalse(_types.Converts(Is("EqualityComparer", one), Is("EqualityComparer", derived)));
        Assert.IsFalse(_types.Converts(Is("IEqualityComparer", derived), Is("IEqualityComparer", one)));
    }

    [TestMethod]
    public void DelegatesTakeMoreAndGiveLess()
    {
        var one = Class(0x02000002, _types.Object);
        var derived = Class(0x02000003, one);
        int Func(int takes, int gives) => _types.Of(ProgramTypes.Function + "2", takes, gives);
        Assert.IsTrue(_types.Converts(Func(one, derived), Func(derived, one)));
        Assert.IsFalse(_types.Converts(Func(derived, one), Func(one, one)));
        Assert.IsFalse(_types.Converts(Func(one, one), Func(one, derived)));
        Assert.IsTrue(_types.Converts(_types.Of("System.Action`1", one), _types.Of("System.Action`1", derived)));
        Assert.IsFalse(_types.Converts(_types.Of("System.Action`1", derived), _types.Of("System.Action`1", one)));
        Assert.IsFalse(_types.Converts(_types.Of("System.Action`1", derived), _types.Of("System.Action`2", derived, derived)));
    }

    /// <summary>The DLL does not say what a class of another assembly is one of. There no is not an answer, but between types that are known it is.</summary>
    [TestMethod]
    public void WhatIsNotKnownMayConvert()
    {
        var one = Class(0x02000002, _types.Object);
        var other = Class(0x02000003, _types.Object);
        var (narrow, wide) = (_types.Of("System.ArgumentException", true), _types.Of("System.Exception", true));
        var own = Class(0x02000004, narrow);
        void Maybe(int from, int to)
        {
            Assert.IsFalse(_types.Converts(from, to));
            Assert.IsTrue(_types.MayConvert(from, to));
        }

        void Never(int from, int to)
        {
            Assert.IsFalse(_types.Converts(from, to));
            Assert.IsFalse(_types.MayConvert(from, to));
        }

        Maybe(0, _types.ArrayOf(one));
        Maybe(_types.ArrayOf(one), 0);
        Maybe(Is("HashSet", one), Is("IEnumerable", one));
        Maybe(_types.ArrayOf(narrow), Is("IReadOnlyList", wide));
        Maybe(_types.ArrayOf(own), Is("IReadOnlyList", wide));
        Maybe(Is("IEqualityComparer", wide), Is("IEqualityComparer", narrow));
        Maybe(_types.ArrayOf(Is("List", one)), Is("IEnumerable", _types.Of("System.Collections.ICollection", true)));
        Maybe(_types.Meet(Is("HashSet", one), _types.ArrayOf(one)), Is("IEnumerable", one));
        Never(_types.ArrayOf(one), _types.ArrayOf(other));
        Never(Is("List", one), Is("IEnumerable", other));
        Never(Is("IEnumerable", one), _types.ArrayOf(one));
        Never(Is("List", narrow), Is("List", wide));
        Never(_types.ArrayOf(_types.Of("System.Int32", false)), Is("IEnumerable", wide));
        Never(_types.Meet(Is("HashSet", one), _types.ArrayOf(one)), Is("IEnumerable", other));
        Assert.IsTrue(_types.MayConvert(_types.ArrayOf(one), Is("IEnumerable", one)), "What does convert.");
    }

    [TestMethod]
    public void WhereTwoPathsMeetBothHaveToConvert()
    {
        var one = Class(0x02000002, _types.Object);
        var other = Class(0x02000003, _types.Object);
        var (rows, list, cells) = (_types.ArrayOf(one), Is("List", one), _types.ArrayOf(other));
        var both = _types.Meet(rows, list);
        Assert.AreEqual(rows, _types.Meet(rows, rows));
        Assert.AreEqual(0, _types.Meet(rows, 0));
        Assert.AreEqual(0, _types.Meet(0, rows));
        Assert.AreEqual(both, _types.Meet(list, rows));
        Assert.AreEqual(both, _types.Meet(both, rows));
        Assert.IsTrue(_types.IsFollowed(both));
        Assert.IsTrue(_types.Converts(both, Is("IEnumerable", one)));
        Assert.IsFalse(_types.Converts(_types.Meet(both, cells), Is("IEnumerable", one)));
        Assert.IsTrue(_types.Converts(_types.Meet(both, cells), Is("IEnumerable", _types.Object)));
    }

    [TestMethod]
    public void OnlyWhatTheCallCanReachIsFollowed()
    {
        var one = Class(0x02000002, _types.Object);
        var rows = Class(0x02000003, Is("IEnumerable", one));
        var narrower = Class(0x02000004, rows);
        var handler = _types.Of(0x02000005, true);
        _types.Derives(handler, [_types.Of("System.MulticastDelegate", true)], false, true);
        foreach (var type in new[] { _types.ArrayOf(one), Is("List", one), Is("IEqualityComparer", one), rows, narrower, handler, _types.Of(ProgramTypes.Function + "1", one), _types.Of("System.Action`1", one) })
        {
            Assert.IsTrue(_types.IsFollowed(type));
        }

        foreach (var type in new[] { 0, one, _types.Object, Is("HashSet", one), _types.Of(0x02000006, true) })
        {
            Assert.IsFalse(_types.IsFollowed(type));
        }

        Assert.IsTrue(_types.Converts(narrower, Is("IEnumerable", one)));
        Assert.IsFalse(_types.Converts(rows, narrower));
    }

    /// <summary>For a parameter of a class the runtime may run the methods of that class, so a delegate must not bring another object. Interfaces ask the object itself.</summary>
    [TestMethod]
    public void AMethodTakesOnlyObjectsOfItsClass()
    {
        var key = _types.Of(0x02000001, true);
        _types.Derives(key, [], false, false);
        var one = Class(0x02000002, _types.Object);
        var derived = Class(0x02000003, one);
        Assert.IsTrue(_types.Takes(one, derived));
        Assert.IsFalse(_types.Takes(derived, one));
        Assert.IsFalse(_types.Takes(one, 0));
        Assert.IsTrue(_types.Takes(key, one));
        Assert.IsTrue(_types.Takes(0, one));
    }

    /// <summary>The tables of a DLL can name a class as its own base, and a class can be a comparer of comparers of itself. Neither question goes on for ever, and the answer is no.</summary>
    [TestMethod]
    public void QuestionsWithoutAnEndAreAnsweredWithNo()
    {
        var round = _types.Of(0x02000002, true);
        var back = Class(0x02000003, round);
        _types.Derives(round, [back], true, false);
        Assert.IsTrue(_types.Converts(back, round));
        Assert.IsFalse(_types.Converts(back, _types.ArrayOf(round)));

        var circle = _types.Of(0x02000004, true);
        _types.Derives(circle, [Is("IEqualityComparer", Is("IEqualityComparer", circle))], true, false);
        Assert.IsFalse(_types.Converts(circle, Is("IEqualityComparer", circle)));

        var (deep, wide) = (back, _types.Object);
        for (var depth = 0; depth < 5; depth++)
        {
            Assert.AreEqual(depth < 4, _types.Converts(deep, wide), $"{depth}");
            (deep, wide) = (_types.ArrayOf(deep), _types.ArrayOf(wide));
        }
    }
}
