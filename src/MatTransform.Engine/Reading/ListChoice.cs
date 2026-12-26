namespace MatTransform.Engine.Reading;

/// <summary>
/// Which list holds the articles. Lists inside of lists are the hard part: tiers, variants and pictures belong to an article, but articles also belong to a category.
/// An article has a price and says which one it is. So an entry with both of them keeps everything inside of it, and one without a price gives way to the articles in it.
/// The user sees all lists and can take another one while making a profile, but a stored profile runs with nobody looking: it should name its list.
/// </summary>
internal static class ListChoice
{
    /// <summary>An article has fewer tiers than this, a category most often more articles.</summary>
    private const int ManyInOne = 50;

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
            if (articles.Count == 1 && !entry.IsArticle && !article.IsPartOf(entry))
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
        /// <summary>The numbers and names among the values.</summary>
        private readonly List<ListNode> _labels = [];
        private int _values;
        private bool _hasQuantity;
        private bool _hasPrice;
        private bool _hasAmount;

        public ListNode Node { get; } = node;

        /// <summary>The lists inside, each of them already compared with the lists inside of itself, and an article that stands alone.</summary>
        public List<Entry> Lists { get; } = [];

        public bool HasIdentity => _labels.Count > 0;

        public bool HasNumber => _labels.Exists(label => label.HasNumbersOfItsOwn);

        private bool HasNumberAndName => _labels.Exists(IsNumber) && !_labels.TrueForAll(IsNumber);

        public bool IsArticle => _hasPrice && HasIdentity;

        /// <summary>The entry that stands for everything from here on: this one, or one from a list inside. Null when there is none.</summary>
        public Entry? Best
        {
            get
            {
                var inner = Lists.MaxBy(list => (list.IsArticle, list.Node.Meaning.IsArticles, list.HasNumber, (long)list.Node.Rows * Math.Max(1, list._values)));
                return !Node.IsList && !IsArticle ? inner : inner is not null && inner.TakesPlaceOf(this) ? inner : this;
            }
        }

        private bool HoldsPrice => _hasPrice || (_hasAmount && Node.Meaning.IsPrice);

        /// <summary>Nothing but an article has such a name or such a number.</summary>
        private bool IsSurelyArticle => (Node.IsList && Node.Meaning.IsArticles) || _labels.Exists(label => label.Meaning.IsArticleNumber);

        /// <summary>Comes only once, or is called price list or customer, and shows no sign of an article: its number and name may well be those of the whole list.</summary>
        private bool MayBeHead => (Node.Rows == 1 || Node.Meaning.IsGroup) && !Node.Meaning.IsArticles && !_hasPrice && !IsSurelyArticle;

        public void TakeValue(ListNode value)
        {
            _values++;
            _hasQuantity |= value.Meaning.IsQuantity;
            _hasAmount |= value.HasAmounts && !value.Meaning.IsNoPrice;
            _hasPrice |= value.HasAmounts && value.Meaning.IsPrice;
            if (value.IsLabel)
            {
                _labels.Add(value);
            }
        }

        public void TakeValues(Entry wrapper)
        {
            _values += wrapper._values;
            _hasQuantity |= wrapper._hasQuantity;
            _hasAmount |= wrapper._hasAmount && !wrapper.Node.Meaning.IsNoPrice;
            _hasPrice |= wrapper.HoldsPrice && !wrapper.Node.Meaning.IsNoPrice;
            _labels.AddRange(wrapper._labels);
        }

        /// <summary>The price of its tiers is the price of this entry.</summary>
        public void TakeList(Entry list)
        {
            if (list.HoldsPrice && HasIdentity && !IsFullOf(list) && list.IsPartOf(this))
            {
                _hasPrice = true;
            }
            else
            {
                Lists.Add(list);
            }
        }

        /// <summary>
        /// Tiers, and prices for groups of customers, have a price and nothing that says which article it is. What counts is each entry around them: the same articles may well come
        /// again in the next store. Lists called tiers or prices, and the parts of what is surely an article, need a clear number to be articles themselves. Below what may be the
        /// head of the file a name is enough: articles in the wrong list can be seen, but nobody sees the ones that are missing.
        /// </summary>
        public bool IsPartOf(Entry outer)
        {
            if (!outer.HasIdentity || Node.Parent is not { } around)
            {
                return false;
            }

            if (Node.Meaning.IsTiers)
            {
                return !_labels.Exists(label => outer.MayBeHead
                    ? label.Meaning.IsArticleNumber || !(label.StaysTheSame || (_hasQuantity && label.Meaning.IsId))
                    : label.Meaning.IsArticleNumber && label.DiffersInside(around) == true);
            }

            // {"id":3,"name":"Lampe","mainDetail":{"number":"A1"}} is one article, and so is everything in it
            if (!Node.IsList && !Node.Meaning.IsArticles && outer.Node.IsList && outer.HasNumberAndName)
            {
                return true;
            }

            var isCalledSo = Node.Meaning.IsArticles;
            var different = _labels.FindAll(label => label.DiffersInside(around) ?? (isCalledSo || label.Meaning.IsArticleNumber || !label.ComesAgain));
            if (outer.IsSurelyArticle && !isCalledSo)
            {
                return !different.Exists(label => label.Meaning.IsArticleNumber || label.HasNumbersOfItsOwn);
            }

            // a single object needs more than one name, because it differs from nothing
            return different.Count < (Node.IsList || isCalledSo || different.Exists(label => label.Meaning.IsArticleNumber) ? 1 : 2);
        }

        /// <summary>
        /// An article never gives way, and an entry without a price always gives way to the articles in it. Else the better number or name wins, and to be a list, or a long one,
        /// counts as much as the step from a name to a number. Without a price only numbers of its own, its length or its name make a list more than the pictures of something.
        /// </summary>
        public bool TakesPlaceOf(Entry outer)
        {
            if (outer.IsArticle || IsArticle)
            {
                return !outer.IsArticle;
            }

            var isFull = outer.IsFullOf(this);
            return (Standing + (isFull ? 1 : 0) > outer.Standing && (isFull || HasNumber)) || (HasIdentity && Node.Meaning.IsArticles && !outer.IsSurelyArticle);
        }

        private static bool IsNumber(ListNode label) => label.Meaning.IsNumber || label.Meaning.IsId;

        private int Standing => (HasNumber ? 2 : HasIdentity ? 1 : 0) + (Node.IsList ? 1 : 0);

        private bool IsFullOf(Entry list) => list.Node.Rows / Math.Max(1, Node.Rows) >= ManyInOne;
    }
}
