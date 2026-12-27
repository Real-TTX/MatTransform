using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace MatTransform.Tests.Support;

/// <summary>Price lists of invented suppliers in every kind the app reads, as small or as large as a test needs them.</summary>
internal static class Lists
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Office = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public static readonly string[] Head = ["Artikel-Nr.", "Bezeichnung", "EAN", "Netto-EK", "VPE", "Bestand"];

    /// <summary>The same six columns in all files.</summary>
    public static IEnumerable<object[]> Rows(int count) => Enumerable.Range(1, count).Select(i => new object[]
    {
        $"FK-{10_000 + i}", $"Ordner A4 breit, Farbe {i % 12}", (4_006_381_000_000 + i).ToString(CultureInfo.InvariantCulture), 1.25 + (i % 400), i % 10 + 1, i % 97,
    });

    public static byte[] Csv(int rows = 3) => Encoding.UTF8.GetBytes(string.Join("\r\n", Rows(rows).Prepend(Head).Select(row => string.Join(';', row.Select(cell => cell is double price ? price.ToString("0.00", CultureInfo.GetCultureInfo("de-DE")) : cell)))));

    public static byte[] Json(int rows = 3) => Encoding.UTF8.GetBytes($$"""
        { "supplier": "Lindvogel", "stores": [ { "id": 1, "city": "Musterstadt" } ], "articles": [ {{string.Join(",\n", Rows(rows).Select(row => string.Create(CultureInfo.InvariantCulture, $$"""{ "sku": "{{row[0]}}", "name": "{{row[1]}}", "price": {{row[3]}} }""")))}} ] }
        """);

    public static byte[] Xml(int rows = 3) => Encoding.UTF8.GetBytes($"""
        <?xml version="1.0" encoding="UTF-8"?>
        <catalog><articles>{string.Concat(Rows(rows).Select(row => string.Create(CultureInfo.InvariantCulture, $"<article><sku>{row[0]}</sku><name>{row[1]}</name><price>{row[3]}</price></article>\n")))}</articles></catalog>
        """);

    public static byte[] Xlsx(int rows = 3)
    {
        using var stream = new MemoryStream();
        WriteXlsx(stream, Rows(rows).Prepend(Head));
        return stream.ToArray();
    }

    /// <summary>A workbook with these sheets.</summary>
    public static byte[] Workbook(params (string Name, IEnumerable<object[]> Rows)[] sheets)
    {
        using var stream = new MemoryStream();
        WriteXlsx(stream, sheets);
        return stream.ToArray();
    }

    public static void WriteXlsx(Stream target, IEnumerable<object[]> rows, string sheet = "Preise") => WriteXlsx(target, [(sheet, rows)]);

    /// <summary>A workbook the way Excel writes it: every text once in a list of its own, the cells only name its place.</summary>
    private static void WriteXlsx(Stream target, (string Name, IEnumerable<object[]> Rows)[] sheets)
    {
        using var zip = new ZipArchive(target, ZipArchiveMode.Create, leaveOpen: true);
        Part(zip, "[Content_Types].xml", """<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/></Types>""");
        Part(zip, "_rels/.rels", $"""<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="r1" Type="{Office}/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
        Part(zip, "xl/workbook.xml", $"""<workbook xmlns="{Main}" xmlns:r="{Office}"><sheets>{string.Concat(sheets.Select((sheet, i) => $"<sheet name=\"{sheet.Name}\" sheetId=\"{i + 1}\" r:id=\"s{i + 1}\"/>"))}</sheets></workbook>""");
        Part(zip, "xl/_rels/workbook.xml.rels", $"""<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">{string.Concat(sheets.Select((_, i) => $"<Relationship Id=\"s{i + 1}\" Type=\"{Office}/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>"))}<Relationship Id="t1" Type="{Office}/sharedStrings" Target="sharedStrings.xml"/></Relationships>""");

        var texts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (place, sheet) in sheets.Index())
        {
            var number = 0;
            using var writer = Open(zip, $"xl/worksheets/sheet{place + 1}.xml");
            writer.Write($"""<worksheet xmlns="{Main}"><sheetData>""");
            foreach (var row in sheet.Rows)
            {
                writer.Write(string.Create(CultureInfo.InvariantCulture, $"""<row r="{++number}">"""));
                for (var i = 0; i < row.Length; i++)
                {
                    var at = $"{(char)('A' + i)}{number}";
                    if (row[i] is string text)
                    {
                        texts.TryAdd(text, texts.Count);
                        writer.Write($"""<c r="{at}" t="s"><v>{texts[text]}</v></c>""");
                    }
                    else
                    {
                        writer.Write(string.Create(CultureInfo.InvariantCulture, $"""<c r="{at}"><v>{row[i]}</v></c>"""));
                    }
                }

                writer.Write("</row>");
            }

            writer.Write("</sheetData></worksheet>");
        }

        using var list = Open(zip, "xl/sharedStrings.xml");
        list.Write($"""<sst xmlns="{Main}" uniqueCount="{texts.Count}">""");
        foreach (var text in texts.Keys)
        {
            list.Write($"<si><t>{SecurityElement.Escape(text)}</t></si>");
        }

        list.Write("</sst>");
    }

    /// <summary>A workbook of Excel 97, with nothing in it but what a reader needs.</summary>
    public static byte[] Xls(int rows = 3)
    {
        var sheet = Record(0x0809, U16(0x0600), U16(0x0010), new byte[12]); // the sheet begins
        var all = Rows(rows).Prepend(Head).ToList();
        sheet = [.. sheet, .. Record(0x0200, U32(0), U32(all.Count), U16(0), U16(Head.Length), U16(0))]; // how large it is
        sheet = [.. sheet, .. all.SelectMany((row, r) => row.SelectMany((cell, c) => cell is string text
            ? Record(0x0204, U16(r), U16(c), U16(0), U16(text.Length), [1], Encoding.Unicode.GetBytes(text))
            : Record(0x0203, U16(r), U16(c), U16(0), BitConverter.GetBytes(Convert.ToDouble(cell, CultureInfo.InvariantCulture))))), .. Record(0x000A)];

        byte[] name = [6, 1, .. Encoding.Unicode.GetBytes("Preise")];
        var start = Record(0x0809, U16(0x0600), U16(0x0005), new byte[12]);
        var end = Record(0x000A);
        var place = start.Length + 4 + 6 + name.Length + end.Length;
        return Compound("Workbook", [.. start, .. Record(0x0085, U32(place), U16(0), name), .. end, .. sheet]);

        static byte[] Record(int kind, params byte[][] parts) => [.. U16(kind), .. U16(parts.Sum(part => part.Length)), .. parts.SelectMany(part => part)];
    }

    /// <summary>What Excel writes when somebody has set a password: the workbook lies encrypted in an envelope of the old kind.</summary>
    /// <param name="version">4 is what Excel writes.</param>
    /// <param name="keyBits">How long the key is; Excel takes 128.</param>
    /// <param name="saltSize">16 in every whole file.</param>
    public static byte[] WithPassword(int version = 4, int keyBits = 128, int saltSize = 16)
    {
        var provider = Encoding.Unicode.GetBytes("Microsoft Enhanced RSA and AES Cryptographic Provider\0");
        byte[] info =
        [
            .. U16(version), .. U16(2), .. U32(0x24), .. U32(32 + provider.Length),
            .. U32(0x24), .. U32(0), .. U32(0x660E), .. U32(0x8004), .. U32(keyBits), .. U32(0x18), .. U32(0), .. U32(0), .. provider, // AES with 128 bits
            .. U32(saltSize), .. new byte[16 + 16], .. U32(20), .. new byte[32], // what a password is compared with
        ];
        return Compound("EncryptedPackage", info, "EncryptionInfo");
    }

    /// <summary>A workbook with one part that is this large once it is unpacked. It is nothing but blanks, so the file itself stays small.</summary>
    /// <param name="kind">What the workbook says it is, for example <c>sharedStrings</c>.</param>
    public static byte[] Bloated(string kind, string part, int megabytes)
    {
        using var target = new MemoryStream();
        using (var zip = new ZipArchive(target, ZipArchiveMode.Create, leaveOpen: true))
        {
            Part(zip, "xl/workbook.xml", "<workbook/>");
            Part(zip, "xl/_rels/workbook.xml.rels", $"""<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="p1" Type="{Office}/{kind}" Target="{part}"/></Relationships>""");
            using var content = zip.CreateEntry("xl/" + part, CompressionLevel.Fastest).Open();
            var blanks = new byte[1024 * 1024];
            Array.Fill(blanks, (byte)' ');
            for (var i = 0; i < megabytes; i++)
            {
                content.Write(blanks);
            }
        }

        return target.ToArray();
    }

    /// <summary>The envelope of the old Office files: a little file system with sectors of 512 bytes.</summary>
    private static byte[] Compound(string stream, byte[] content, string? second = null)
    {
        const int sector = 512;
        const uint end = 0xFFFFFFFE;
        var length = Math.Max(content.Length, 4096); // anything smaller would have to lie in the drawer for small streams
        var sectors = (length + sector - 1) / sector;
        var tables = (sectors + 1) / 128 + 1;
        while ((sectors + 1 + tables + 127) / 128 > tables)
        {
            tables++;
        }

        var file = new byte[(1 + tables + 1 + sectors) * sector];
        byte[] mark = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];
        mark.CopyTo(file, 0);
        Put(24, U16(0x3E), U16(3), U16(0xFFFE), U16(9), U16(6));
        Put(44, U32(tables), U32(tables), U32(0), U32(4096), BitConverter.GetBytes(end), U32(0), BitConverter.GetBytes(end), U32(0));
        for (var i = 0; i < 109; i++)
        {
            Put(76 + i * 4, i < tables ? U32(i) : U32(-1));
        }

        for (var i = 0; i < tables * 128; i++)
        {
            var next = i < tables ? U32(-3) : i == tables || i == tables + sectors ? BitConverter.GetBytes(end) : i < tables + sectors ? U32(i + 1) : U32(-1);
            Put(sector + i * 4, next);
        }

        Entry(0, "Root Entry", 5, child: 1, start: -2, size: 0);
        Entry(1, stream, 2, child: -1, start: tables + 1, size: length, right: second is null ? -1 : 2);
        if (second is not null)
        {
            Entry(2, second, 2, child: -1, start: tables + 1, size: length);
        }

        content.CopyTo(file, (tables + 2) * sector);
        return file;

        void Put(int at, params byte[][] parts) => parts.SelectMany(part => part).ToArray().CopyTo(file, at);

        void Entry(int place, string name, byte kind, int child, int start, int size, int right = -1)
        {
            var at = (1 + tables) * sector + place * 128;
            Put(at, Encoding.Unicode.GetBytes(name));
            Put(at + 64, U16((name.Length + 1) * 2), [kind, 1], U32(-1), U32(right), U32(child));
            Put(at + 116, U32(start), U32(size));
        }
    }

    private static void Part(ZipArchive zip, string name, string content)
    {
        using var writer = Open(zip, name);
        writer.Write(content);
    }

    private static StreamWriter Open(ZipArchive zip, string name) => new(zip.CreateEntry(name, CompressionLevel.Fastest).Open(), new UTF8Encoding(false), 64 * 1024);

    private static byte[] U16(int value) => BitConverter.GetBytes((ushort)value);

    private static byte[] U32(int value) => BitConverter.GetBytes(value);
}
