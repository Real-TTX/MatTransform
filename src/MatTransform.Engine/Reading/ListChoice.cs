namespace MatTransform.Engine.Reading;

/// <summary>
/// Which list holds the articles. Lists inside of lists are the hard part: tiers, variants and pictures belong to an article, but articles also belong to a category.
/// An article has a price and says which one it is. So an entry with both of them keeps everything inside of it, and one without a price gives way to the articles in it.
/// A wrong choice is not lost, because the user sees all lists and can take another one.
/// </summary>
internal static class ListChoice
{
    /// <summary>An article has fewer tiers than this, a category most often more articles.</summary>
    private const int ManyInOne = 50;

    /// <summary>How well an entry says which one it is.</summary>
    private enum Identity
    {
        None,

        /// <summary>A name, or a number that other entries have as well.</summary>
        Name,
        Number,
    }

    /// <summary>The list with the articles, or the only article of the file. Null when there is neither.</summary>
    public static ListNode? Best(ListNode root)
    {
        var all = Weigh(root);
        root.IsArticle |= all.IsArticle;
        if (all.Best is { HasIdentity: true } best)
        {
            return best.Node;
        }

        // a single article without a price
        return root.All().FirstOrDefault(node => node.Children.Values.Any(child => !child.IsRecord && child.HasNumbersOfItsOwn)) ?? all.Best?.Node;
    }

    private static Entry Weigh(ListNode node)
    {
        var entry = new Entry(node);
        if (node.HasText)
        {
            entry.TakeValue(node);
        }

        var inside = new List<Entry>();
        foreach (var child in node.Children.Values)
        {
            if (child.IsRecord)
            {
                inside.Add(Weigh(child));
            }
            else
            {
                entry.TakeValue(child);
            }
        }

        var lists = inside.FindAll(inner => inner.Node.IsList).ConvertAll(inner => inner.Best!);
        var articles = inside.FindAll(inner => !inner.Node.IsList && inner.IsArticle);
        foreach (var wrapper in inside.Where(inner => !inner.Node.IsList && !inner.IsArticle))
        {
            // an object that is no article only wraps its values: price/net
            entry.TakeValues(wrapper);
            lists.AddRange(wrapper.Lists);
        }

        lists.ForEach(entry.TakeList);
        foreach (var article in articles)
        {
            // two of them beside each other are parts of something
            article.Node.IsArticle = articles.Count == 1;
            if (articles.Count == 1 && article.TakesPlaceOf(entry))
            {
                entry.Lists.Add(article.Best!);
            }
            else
            {
                entry.TakeValues(article);
                entry.Lists.AddRange(article.Lists);
            }
        }

        // it gives way to the articles inside of it, but the user may mean it all the same
        node.IsArticle = !node.IsList && entry is { HasNumber: true, Lists.Count: > 0 };
        return entry;
    }

    /// <summary>What the entries of a list, or a single object, are made of. Objects inside of them count as if their values were their own.</summary>
    private sealed class Entry(ListNode node)
    {
        private int _values;
        private bool _hasPrice;
        private bool _hasAmount;
        private Identity _identity;

        public ListNode Node { get; } = node;

        /// <summary>The lists inside, each of them already compared with the lists inside of itself, and an article that stands alone.</summary>
        public List<Entry> Lists { get; } = [];

        public bool HasIdentity => _identity > Identity.None;

        public bool HasNumber => _identity == Identity.Number;

        public bool IsArticle => _hasPrice && HasIdentity;

        /// <summary>The entry that stands for everything from here on: this one, or one from a list inside. Null when there is none.</summary>
        public Entry? Best
        {
            get
            {
                var inner = Lists.MaxBy(list => (list.IsArticle, list.HasNumber, (long)list.Node.Rows * Math.Max(1, list._values)));
                return !Node.IsList && !IsArticle ? inner : inner is not null && inner.TakesPlaceOf(this) ? inner : this;
            }
        }

        private bool HoldsPrice => _hasPrice || (_hasAmount && Node.Meaning.IsPrice);

        public void TakeValue(ListNode value)
        {
            _values++;
            _hasAmount |= value.HasAmounts && !value.Meaning.IsNoPrice;
            _hasPrice |= value.HasAmounts && value.Meaning.IsPrice;
            Identify(value.HasNumbersOfItsOwn ? Identity.Number : value.HasText && value.Meaning.IsLabel ? Identity.Name : Identity.None);
        }

        public void TakeValues(Entry wrapper)
        {
            _values += wrapper._values;
            _hasAmount |= wrapper._hasAmount && !wrapper.Node.Meaning.IsNoPrice;
            _hasPrice |= wrapper.HoldsPrice && !wrapper.Node.Meaning.IsNoPrice;
            Identify(wrapper._identity);
        }

        /// <summary>Tiers have a price and nothing that says which article it is, so it is the price of this entry.</summary>
        public void TakeList(Entry list)
        {
            var areTiers = list.HoldsPrice && !list.HasNumber && !IsFullOf(list)
                && (HasNumber || (HasIdentity && list.Node.Meaning.IsPrice));
            if (areTiers)
            {
                _hasPrice = true;
            }
            else
            {
                Lists.Add(list);
            }
        }

        /// <summary>
        /// An article never gives way. Else the better number or name wins, and to be a list, or a long one, counts as much as the step from a name to a number.
        /// Without a price only numbers of its own or its length make a list more than the pictures of something.
        /// </summary>
        public bool TakesPlaceOf(Entry outer)
        {
            var isFull = outer.IsFullOf(this);
            var (own, other) = (Standing + (isFull ? 1 : 0), outer.Standing);
            return !outer.IsArticle && (IsArticle ? own >= other : own > other && (isFull || HasNumber));
        }

        private int Standing => (int)_identity + (Node.IsList ? 1 : 0);

        private bool IsFullOf(Entry list) => list.Node.Rows / Math.Max(1, Node.Rows) >= ManyInOne;

        private void Identify(Identity identity) => _identity = identity > _identity ? identity : _identity;
    }
}
