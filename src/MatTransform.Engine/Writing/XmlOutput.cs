using System.Text;
using System.Xml;
using System.Xml.Linq;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Writing;

internal static class XmlOutput
{
    /// <summary>Every element inside another one takes a piece of the stack while it is written. JSON has the same limit.</summary>
    private const int Deepest = 64;

    public static WriteResult Write(Stream stream, XmlFormat format, List<OutputColumn> columns, IEnumerable<ResultRow> rows)
    {
        var (document, place) = string.IsNullOrWhiteSpace(format.Template) ? FromPath(format.Path) : Template(format);
        var element = NameIn(place, format.Element, "article");
        var names = columns.ConvertAll(column => NameIn(place, column.Field.TechnicalName, "field"));
        if (names.GroupBy(name => name).FirstOrDefault(group => group.Count() > 1) is { } twice)
        {
            throw new OutputException(OutputProblem.NameTwice, twice.Key.Local);
        }

        var changed = new SortedSet<Rune>();
        using var writer = XmlWriter.Create(stream, new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = format.Indented,
            IndentChars = "  ",
            NewLineChars = "\n",
            NewLineHandling = NewLineHandling.None,
            CloseOutput = false,
        });
        var count = 0;
        if (document.Declaration?.Standalone == "yes")
        {
            writer.WriteStartDocument(standalone: true);
        }
        else
        {
            writer.WriteStartDocument();
        }

        foreach (var node in document.Nodes())
        {
            switch (node)
            {
                case XElement root:
                    WriteElement(root);
                    break;
                case XDocumentType type:
                    writer.WriteDocType(type.Name, type.PublicId, type.SystemId, null);
                    break;
                default:
                    node.WriteTo(writer);
                    break;
            }
        }

        writer.WriteEndDocument();
        writer.Flush();
        return new WriteResult(count, changed);

        void WriteElement(XElement current)
        {
            writer.WriteStartElement(current.GetPrefixOfNamespace(current.Name.Namespace), current.Name.LocalName, current.Name.NamespaceName);
            foreach (var attribute in current.Attributes())
            {
                var prefix = attribute.IsNamespaceDeclaration ? (attribute.Name.LocalName == "xmlns" ? null : "xmlns") : current.GetPrefixOfNamespace(attribute.Name.Namespace);
                writer.WriteAttributeString(prefix, attribute.Name.LocalName, attribute.Name.NamespaceName.Length == 0 ? null : attribute.Name.NamespaceName, attribute.Value);
            }

            foreach (var node in current.Nodes())
            {
                if (node is XElement child)
                {
                    WriteElement(child);
                }
                else
                {
                    node.WriteTo(writer);
                }
            }

            if (ReferenceEquals(current, place))
            {
                foreach (var row in rows)
                {
                    WriteRow(row);
                    count++;
                }
            }

            writer.WriteEndElement();
        }

        void WriteRow(ResultRow row)
        {
            writer.WriteStartElement(element.Prefix, element.Local, element.Namespace);
            for (var i = 0; i < columns.Count; i++)
            {
                if (Text(columns[i], row.Values[columns[i].Place]) is { } text)
                {
                    writer.WriteStartElement(names[i].Prefix, names[i].Local, names[i].Namespace);
                    writer.WriteString(Allowed(text, changed));
                    writer.WriteEndElement();
                }
            }

            writer.WriteEndElement();
        }

        string? Text(OutputColumn column, Value value) => value.Kind switch
        {
            ValueKind.Empty when format.EmptyFields == EmptyFields.LeaveOut => null,
            ValueKind.Empty when format.EmptyFields == EmptyFields.ZeroOrEmptyText && column.IsNumber => "0",
            ValueKind.Empty when format.EmptyFields == EmptyFields.ZeroOrEmptyText && column.Field.Type == Mapping.FieldType.YesNo => format.No,
            ValueKind.Empty => string.Empty,
            ValueKind.Number => column.NumberText(value),
            ValueKind.Date => column.DateText(value, format.DatePattern),
            ValueKind.YesNo => value.YesNo ? format.Yes : format.No,
            _ => value.AsText(),
        };
    }

    private static (XDocument Document, XElement Place) FromPath(string? path)
    {
        var names = (path ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (names.Length > Deepest)
        {
            throw new OutputException(OutputProblem.TooDeep);
        }

        XElement? root = null, last = null;
        foreach (var name in names.DefaultIfEmpty("articles"))
        {
            var next = new XElement(ElementName(name, "articles"));
            last?.Add(next);
            root ??= next;
            last = next;
        }

        return (new XDocument(root), last!);
    }

    private static (XDocument Document, XElement Place) Template(XmlFormat format)
    {
        XDocument document;
        try
        {
            // a document type stays, but the file it names is never fetched and entities of its own are refused
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Parse, XmlResolver = null, MaxCharactersFromEntities = 1024, IgnoreWhitespace = true };
            var text = format.Template!.TrimStart(OutputWriter.Mark).Trim();
            DemandFlat(text, settings);
            using var reader = XmlReader.Create(new StringReader(text), settings);
            document = XDocument.Load(reader);
        }
        catch (XmlException e)
        {
            throw new OutputException(OutputProblem.TemplateInvalid, e.LineNumber > 0 ? $"line {e.LineNumber}" : null, e);
        }

        if (!string.IsNullOrWhiteSpace(document.DocumentType?.InternalSubset))
        {
            throw new OutputException(OutputProblem.TemplateInvalid, "DOCTYPE");
        }

        var root = document.Root!;

        var steps = (format.Path ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (steps.Length == 0)
        {
            // a comment may say what belongs here
            return (document, root.DescendantsAndSelf().FirstOrDefault(element => !element.Nodes().Any(node => node is XElement or XText)) ?? throw new OutputException(OutputProblem.NoPlaceForRows));
        }

        // of two shops only the second one may have the place
        IEnumerable<XElement> places = root.Name.LocalName == steps[0] ? [root] : [];
        foreach (var step in steps.Skip(1))
        {
            places = places.Elements().Where(element => element.Name.LocalName == step);
        }

        return (document, places.FirstOrDefault() ?? throw new OutputException(OutputProblem.PathMissing, format.Path));
    }

    private static void DemandFlat(string text, XmlReaderSettings settings)
    {
        using var reader = XmlReader.Create(new StringReader(text), settings);
        while (reader.Read())
        {
            if (reader.Depth > Deepest)
            {
                throw new OutputException(OutputProblem.TooDeep);
            }
        }
    }

    /// <summary>
    /// The name with its namespace. Without a prefix it belongs to the element around it, else every row would say xmlns="". <c>g:price</c> keeps its prefix when the template declares it;
    /// xmlns is never one.
    /// </summary>
    private static (string? Prefix, string Local, string Namespace) NameIn(XElement place, string name, string otherwise)
    {
        var colon = name.IndexOf(':', StringComparison.Ordinal);
        return colon > 0 && ElementName(name[..colon], string.Empty) is var prefix && prefix == name[..colon] && prefix != "xmlns" && place.GetNamespaceOfPrefix(prefix) is { } space
            ? (prefix, ElementName(name[(colon + 1)..], otherwise), space.NamespaceName)
            : (null, ElementName(name, otherwise), place.GetDefaultNamespace().NamespaceName);
    }

    /// <summary>Technical names are free text, names of elements are not: "Preis netto" becomes Preisnetto, "2nd" becomes _2nd.</summary>
    private static string ElementName(string name, string otherwise)
    {
        var allowed = string.Concat(name.Where(XmlConvert.IsNCNameChar));
        return allowed.Length == 0 ? otherwise : XmlConvert.IsStartNCNameChar(allowed[0]) ? allowed : "_" + allowed;
    }

    /// <summary>XML knows no control characters, not even escaped, and old files are full of them. They stand between two words often enough, so a blank takes their place.</summary>
    private static string Allowed(string text, SortedSet<Rune> changed)
    {
        var clean = true;
        for (var i = 0; i < text.Length && clean; i++)
        {
            clean = XmlConvert.IsXmlChar(text[i]);
        }

        if (clean)
        {
            return text;
        }

        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (XmlConvert.IsXmlChar(text[i]))
            {
                result.Append(text[i]);
            }
            else if (i + 1 < text.Length && XmlConvert.IsXmlSurrogatePair(text[i + 1], text[i]))
            {
                result.Append(text[i]).Append(text[++i]);
            }
            else
            {
                changed.Add(Rune.TryCreate(text[i], out var rune) ? rune : Rune.ReplacementChar);
                if (result.Length > 0 && result[^1] != ' ')
                {
                    result.Append(' ');
                }
            }
        }

        return result.ToString();
    }
}
