using System.Globalization;
using System.IO;
using System.Xml.Linq;

namespace NewLife.Imaging;

/// <summary>XMP 标签模型</summary>
/// <remarks>解析常用 Dublin Core 与 XMP 字段，保留原始 XML 透传能力。完整 Adobe 扩展字段仍按原始块保留。</remarks>
public sealed class XmpProfile
{
    private static readonly XNamespace _xmpMeta = "adobe:ns:meta/";
    private static readonly XNamespace _rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private static readonly XNamespace _dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace _xmp = "http://ns.adobe.com/xap/1.0/";
    private static readonly XNamespace _photoshop = "http://ns.adobe.com/photoshop/1.0/";
    private static readonly XNamespace _xmpRights = "http://ns.adobe.com/xap/1.0/rights/";
    private static readonly XNamespace _iptcCore = "http://iptc.org/std/Iptc4xmpCore/1.0/xmlns/";
    private static readonly XNamespace _xml = "http://www.w3.org/XML/1998/namespace";

    /// <summary>标题</summary>
    public String Title { get; set; }

    /// <summary>说明</summary>
    public String Description { get; set; }

    /// <summary>作者列表</summary>
    public IList<String> Creators { get; } = new List<String>();

    /// <summary>关键词列表</summary>
    public IList<String> Keywords { get; } = new List<String>();

    /// <summary>版权声明</summary>
    public String Rights { get; set; }

    /// <summary>创建工具</summary>
    public String CreatorTool { get; set; }

    /// <summary>创建时间</summary>
    public DateTime? CreateDate { get; set; }

    /// <summary>修改时间</summary>
    public DateTime? ModifyDate { get; set; }

    /// <summary>星级评分，通常 0~5</summary>
    public Int32? Rating { get; set; }

    /// <summary>标签</summary>
    public String Label { get; set; }

    /// <summary>标题摘要</summary>
    public String Headline { get; set; }

    /// <summary>使用说明</summary>
    public String Instructions { get; set; }

    /// <summary>城市</summary>
    public String City { get; set; }

    /// <summary>国家或地区</summary>
    public String Country { get; set; }

    /// <summary>版权状态，true 表示受版权保护</summary>
    public Boolean? CopyrightMarked { get; set; }

    /// <summary>使用条款</summary>
    public String UsageTerms { get; set; }

    /// <summary>版权声明网址</summary>
    public String WebStatement { get; set; }

    /// <summary>作者职务</summary>
    public String AuthorsPosition { get; set; }

    /// <summary>说明撰写人</summary>
    public String CaptionWriter { get; set; }

    /// <summary>分类</summary>
    public String Category { get; set; }

    /// <summary>省/州</summary>
    public String State { get; set; }

    /// <summary>国家代码（ISO 3166）</summary>
    public String CountryCode { get; set; }

    /// <summary>拍摄地点</summary>
    public String Location { get; set; }

    /// <summary>传输参考号</summary>
    public String TransmissionReference { get; set; }

    /// <summary>紧急程度，通常 1~8</summary>
    public Int32? Urgency { get; set; }

    /// <summary>知识产权类型</summary>
    public String IntellectualGenre { get; set; }

    /// <summary>版权所有者列表</summary>
    public IList<String> Owners { get; } = new List<String>();

    /// <summary>补充分类列表</summary>
    public IList<String> SupplementalCategories { get; } = new List<String>();

    /// <summary>主题代码列表</summary>
    public IList<String> SubjectCodes { get; } = new List<String>();

    /// <summary>场景代码列表</summary>
    public IList<String> Scenes { get; } = new List<String>();

    /// <summary>解析 XMP XML</summary>
    /// <param name="data">XMP XML 字节</param>
    /// <returns>解析结果；XML 不合法时返回 null</returns>
    public static XmpProfile Parse(ReadOnlySpan<Byte> data)
    {
        try
        {
            using var stream = new MemoryStream(data.ToArray());
            var document = XDocument.Load(stream);
            var profile = new XmpProfile
            {
                Title = ReadAlt(document, "title"),
                Description = ReadAlt(document, "description"),
                Rights = ReadAlt(document, "rights"),
                CreatorTool = ReadSimple(document, "CreatorTool"),
                CreateDate = ParseDate(ReadSimple(document, "CreateDate")),
                ModifyDate = ParseDate(ReadSimple(document, "ModifyDate")),
                Rating = ParseInt(ReadSimple(document, "Rating")),
                Label = ReadSimple(document, "Label"),
                Headline = ReadSimple(document, "Headline"),
                Instructions = ReadSimple(document, "Instructions"),
                City = ReadSimple(document, "City"),
                Country = ReadSimple(document, "Country"),
                CopyrightMarked = ParseBoolean(ReadSimple(document, "Marked")),
                UsageTerms = ReadSimple(document, "UsageTerms"),
                WebStatement = ReadSimple(document, "WebStatement"),
                AuthorsPosition = ReadSimple(document, "AuthorsPosition"),
                CaptionWriter = ReadSimple(document, "CaptionWriter"),
                Category = ReadSimple(document, "Category"),
                State = ReadSimple(document, "State"),
                CountryCode = ReadSimple(document, "CountryCode"),
                Location = ReadSimple(document, "Location"),
                TransmissionReference = ReadSimple(document, "TransmissionReference"),
                Urgency = ParseInt(ReadSimple(document, "Urgency")),
                IntellectualGenre = ReadSimple(document, "IntellectualGenre"),
            };
            ReadBag(document, "creator", profile.Creators);
            ReadBag(document, "subject", profile.Keywords);
            ReadBag(document, "Owner", profile.Owners);
            ReadBag(document, "SupplementalCategories", profile.SupplementalCategories);
            ReadBag(document, "SubjectCode", profile.SubjectCodes);
            ReadBag(document, "Scene", profile.Scenes);

            return profile;
        }
        catch (Exception ex) when (ex is System.Xml.XmlException || ex is IOException || ex is ArgumentException)
        {
            return null;
        }
    }

    /// <summary>序列化为 XMP XML</summary>
    /// <returns>UTF-8 XMP XML 字节</returns>
    public Byte[] ToByteArray()
    {
        var description = new XElement(_rdf + "Description", new XAttribute(_rdf + "about", ""));
        if (!String.IsNullOrEmpty(Title)) description.Add(CreateAlt("title", Title));
        if (!String.IsNullOrEmpty(Description)) description.Add(CreateAlt("description", Description));
        if (!String.IsNullOrEmpty(Rights)) description.Add(CreateAlt("rights", Rights));
        if (Creators.Count > 0) description.Add(CreateBag("creator", Creators));
        if (Keywords.Count > 0) description.Add(CreateBag("subject", Keywords));
        if (!String.IsNullOrEmpty(CreatorTool)) description.Add(new XElement(_xmp + "CreatorTool", CreatorTool));
        if (CreateDate != null) description.Add(new XElement(_xmp + "CreateDate", FormatDate(CreateDate.Value)));
        if (ModifyDate != null) description.Add(new XElement(_xmp + "ModifyDate", FormatDate(ModifyDate.Value)));
        if (Rating != null) description.Add(new XElement(_xmp + "Rating", Rating.Value));
        if (!String.IsNullOrEmpty(Label)) description.Add(new XElement(_xmp + "Label", Label));
        if (!String.IsNullOrEmpty(Headline)) description.Add(new XElement(_photoshop + "Headline", Headline));
        if (!String.IsNullOrEmpty(Instructions)) description.Add(new XElement(_photoshop + "Instructions", Instructions));
        if (!String.IsNullOrEmpty(City)) description.Add(new XElement(_photoshop + "City", City));
        if (!String.IsNullOrEmpty(Country)) description.Add(new XElement(_photoshop + "Country", Country));
        if (CopyrightMarked != null) description.Add(new XElement(_xmpRights + "Marked", CopyrightMarked.Value ? "True" : "False"));
        if (!String.IsNullOrEmpty(UsageTerms)) description.Add(new XElement(_xmpRights + "UsageTerms", UsageTerms));
        if (!String.IsNullOrEmpty(WebStatement)) description.Add(new XElement(_xmpRights + "WebStatement", WebStatement));
        if (!String.IsNullOrEmpty(AuthorsPosition)) description.Add(new XElement(_photoshop + "AuthorsPosition", AuthorsPosition));
        if (!String.IsNullOrEmpty(CaptionWriter)) description.Add(new XElement(_photoshop + "CaptionWriter", CaptionWriter));
        if (!String.IsNullOrEmpty(Category)) description.Add(new XElement(_photoshop + "Category", Category));
        if (!String.IsNullOrEmpty(State)) description.Add(new XElement(_photoshop + "State", State));
        if (!String.IsNullOrEmpty(TransmissionReference)) description.Add(new XElement(_photoshop + "TransmissionReference", TransmissionReference));
        if (Urgency != null) description.Add(new XElement(_photoshop + "Urgency", Urgency.Value));
        if (!String.IsNullOrEmpty(CountryCode)) description.Add(new XElement(_iptcCore + "CountryCode", CountryCode));
        if (!String.IsNullOrEmpty(Location)) description.Add(new XElement(_iptcCore + "Location", Location));
        if (!String.IsNullOrEmpty(IntellectualGenre)) description.Add(new XElement(_iptcCore + "IntellectualGenre", IntellectualGenre));
        if (Owners.Count > 0) description.Add(CreateRdfBag("Owner", _xmpRights, Owners));
        if (SupplementalCategories.Count > 0) description.Add(CreateRdfBag("SupplementalCategories", _photoshop, SupplementalCategories));
        if (SubjectCodes.Count > 0) description.Add(CreateRdfBag("SubjectCode", _iptcCore, SubjectCodes));
        if (Scenes.Count > 0) description.Add(CreateRdfBag("Scene", _iptcCore, Scenes));

        var document = new XDocument(
            new XElement(_xmpMeta + "xmpmeta",
                new XAttribute(XNamespace.Xmlns + "x", _xmpMeta),
                new XElement(_rdf + "RDF",
                    new XAttribute(XNamespace.Xmlns + "rdf", _rdf),
                    description)));

        using var stream = new MemoryStream();
        document.Save(stream, SaveOptions.DisableFormatting);
        return stream.ToArray();
    }

    private static XElement CreateAlt(String name, String value) =>
        new(_dc + name,
            new XElement(_rdf + "Alt",
                new XElement(_rdf + "li", new XAttribute(_xml + "lang", "x-default"), value)));

    private static XElement CreateBag(String name, IEnumerable<String> values) =>
        new(_dc + name,
            new XElement(_rdf + "Bag",
                values.Where(e => !String.IsNullOrEmpty(e)).Select(e => new XElement(_rdf + "li", e))));

    private static XElement CreateRdfBag(String name, XNamespace space, IEnumerable<String> values) =>
        new(space + name,
            new XElement(_rdf + "Bag",
                values.Where(e => !String.IsNullOrEmpty(e)).Select(e => new XElement(_rdf + "li", e))));

    private static String ReadAlt(XDocument document, String name)
    {
        var element = Find(document, name);
        var item = element?.Descendants().FirstOrDefault(e => e.Name.LocalName == "li");

        return item?.Value;
    }

    private static String ReadSimple(XDocument document, String name) => Find(document, name)?.Value;

    private static void ReadBag(XDocument document, String name, IList<String> values)
    {
        var element = Find(document, name);
        if (element == null) return;

        foreach (var item in element.Descendants().Where(e => e.Name.LocalName == "li"))
        {
            if (!String.IsNullOrEmpty(item.Value)) values.Add(item.Value);
        }
    }

    private static XElement Find(XDocument document, String name) =>
        document.Descendants().FirstOrDefault(e => e.Name.LocalName == name);

    private static DateTime? ParseDate(String value)
    {
        if (String.IsNullOrEmpty(value)) return null;

        return DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var result)
            ? result
            : null;
    }

    private static String FormatDate(DateTime value) => value.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);

    private static Int32? ParseInt(String value) => Int32.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) ? result : null;

    private static Boolean? ParseBoolean(String value) => Boolean.TryParse(value, out var result) ? result : null;
}
