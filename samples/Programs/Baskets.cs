using System;
using System.Collections.Generic;
using Selvage;

namespace Programs;

/// <summary>One article a customer has put into the basket.</summary>
public sealed class Article
{
    public Article(int cents) { Cents = cents; }

    public int Cents { get; }
}

/// <summary>What a customer wants to buy. The lists come from the caller.</summary>
public sealed class Basket
{
    private readonly List<Article> _articles;

    public Basket(List<Article> articles, IReadOnlyList<string> vouchers) { _articles = articles; Vouchers = vouchers; }

    public IReadOnlyList<string> Vouchers { get; }

    // 62 · A list in a field and one behind an interface: both are counted and read, and nothing is thrown for an empty one.
    [Verify]
    public int Shipping()
    {
        Spec.Requires(_articles != null && Vouchers != null);
        Spec.Requires(_articles.Count == 0 || _articles[0] != null);
        Spec.Ensures((int cents) => _articles.Count != 0 || cents == 0);
        Spec.Ensures((int cents) => _articles.Count == 0 || Vouchers.Count == 0 || Vouchers[0] != "SHIPFREE" || cents == 0);
        Spec.Ensures((int cents) => cents == 0 || cents == 490);

#if REFUTED
        // Broken variant: the first voucher is read without asking whether there is one.
        if (Vouchers[0] == "SHIPFREE") return 0;
#else
        if (Vouchers.Count > 0 && Vouchers[0] == "SHIPFREE") return 0;
#endif
        return _articles.Count == 0 || _articles[0].Cents >= 5000 ? 0 : 490;
    }

    // 63 · Whoever asks for an article that is not there gets the exception of the list, and the rule names it.
    [Verify]
    public static int PriceOfSecond(List<Article> articles)
    {
        Spec.Requires(articles != null);
        Spec.Requires(articles.Count < 2 || articles[1] != null);
        Spec.Throws<ArgumentOutOfRangeException>(articles.Count < 2);
        Spec.Ensures((int cents) => cents == articles[1].Cents);

#if REFUTED
        // Broken variant: a basket with one article is not refused.
        return articles.Count == 1 ? 0 : articles[1].Cents;
#else
        return articles[1].Cents;
#endif
    }
}
