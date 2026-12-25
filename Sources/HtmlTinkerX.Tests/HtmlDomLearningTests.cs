using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;

namespace HtmlTinkerX.Tests;

public class HtmlDomLearningTests {
    private static readonly Uri BaseUri = new("https://shop.example/list/");

    private const string Products = """
        <nav><ul><li><a href="/a">Blue lamp</a></li><li><a href="/b">Help</a></li></ul></nav>
        <div class="grid">
          <div class="card featured"><h3><a href="p/1" title="Blue lamp with shade">Blue lamp ...</a></h3><span class="price">$1,012.50</span>
            <a class="tag">home</a><a class="tag">light</a><a class="more">All details</a></div>
          <div class="card"><h3><a href="p/2" title="Desk">Desk</a></h3><span class="price">$80.00</span>
            <a class="tag">office</a><a class="more">All details</a></div>
          <div class="card"><h3><a href="p/3" title="Comfortable chair">Comfortable ...</a></h3><span class="price">Sold out</span>
            <a class="tag">office</a><a class="tag">seat</a><a class="tag">sale</a><a class="more">All details</a></div>
          <div class="card"><h3><a href="p/4" title="Rug">Rug</a></h3><span class="price">$45</span><a class="more">All details</a></div>
        </div>
        """;

    private static Dictionary<string, object?> Example(params (string Name, object? Value)[] fields) =>
        fields.ToDictionary(static field => field.Name, static field => field.Value);

    private static HtmlDomExtractionReport Extract(string html, HtmlLearnedExtraction learned) =>
        HtmlDomExtraction.ExtractReport(html, learned.ItemSelector, learned.Properties, baseUri: learned.BaseUri);

    [Fact]
    public void LearnFromExample_ReturnsEverySimilarRecordWithTypedValues() {
        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(Products, Example(
            ("Price", 1012.5m), ("Title", "Blue lamp with shade"), ("Link", "https://shop.example/list/p/1"), ("Tags", new[] { "home", "light" })), BaseUri);

        HtmlDomExtractionReport report = Extract(Products, learned);

        Assert.True(report.IsValid);
        Assert.Equal(new object?[] { "Blue lamp with shade", "Desk", "Comfortable chair", "Rug" }, report.Records.Select(static record => record.Values["Title"]));
        Assert.Equal(new object?[] { 1012.5m, 80m, null, 45m }, report.Records.Select(static record => record.Values["Price"]));
        Assert.Equal("https://shop.example/list/p/4", report.Records[3].Values["Link"]);
        Assert.Equal(new[] { 2, 1, 3, 0 }, report.Records.Select(static record => ((object?[])record.Values["Tags"]!).Length));
    }

    [Theory]
    [InlineData("€1.234,50", "€7,25")]
    [InlineData("1 234,50 zł", "7,25 zł")]
    [InlineData("CHF 1’234.50", "CHF 7.25")]
    [InlineData("1,234.50 USD", "7.25 USD")]
    public void LearnFromExample_WorksOutTheNumberNotationFromTheExample(string first, string second) {
        string html = $"<ul><li class='row'><b>One</b><i>{first}</i></li><li class='row'><b>Two</b><i>{second}</i></li></ul>";

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Name", "One"), ("Price", 1234.5)));

        Assert.Equal(new object?[] { 1234.5m, 7.25m }, Extract(html, learned).Records.Select(static record => record.Values["Price"]));
    }

    [Fact]
    public void LearnFromExample_KeepsTableColumnsApartAndLeavesOutHeaderRows() {
        const string html = """
            <table><tr><th>Country</th><th>2022</th><th>2023</th></tr>
            <tr><td>India</td><td>1,425</td><td>1,438</td></tr>
            <tr><td>China</td><td>n/a</td><td>1,422</td></tr>
            <tr><td>Poland</td><td>39</td><td>38</td></tr></table>
            """;

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Name", "India"), ("Before", 1425), ("After", 1438)));
        IReadOnlyList<HtmlDomExtractionRecord> records = Extract(html, learned).Records;

        Assert.Equal(new object?[] { "India", "China", "Poland" }, records.Select(static record => record.Values["Name"]));
        // The missing value stays missing instead of returning the next column.
        Assert.Equal(new object?[] { 1425, null, 39 }, records.Select(static record => record.Values["Before"]));
        Assert.Equal(new object?[] { 1438, 1422, 38 }, records.Select(static record => record.Values["After"]));
    }

    [Fact]
    public void LearnFromExample_KeepsARowTogetherWhenItsCellsAlternate() {
        string html = "<table>" + string.Concat(Enumerable.Range(1, 8).Select(static number =>
            $"<tr><td>City {number}</td><td>{number}00</td><td>x{number}</td><td>{number}0</td><td>y{number}</td><td>{number}</td></tr>")) + "</table>";

        Assert.Equal(8, HtmlDomExtraction.LearnFromExample(html, Example(("Name", "City 2"), ("Size", 200))).ItemCount);
    }

    [Fact]
    public void LearnFromExample_ReadsAValueInsideFixedWords() {
        const string html = "<p class='by'>Posted by Ada (author)</p><p class='by'>Posted by Grace (author)</p>";

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Author", "Ada")));

        Assert.Equal(new object?[] { "Ada", "Grace" }, Extract(html, learned).Records.Select(static record => record.Values["Author"]));
    }

    [Fact]
    public void LearnFromExample_MatchesADateShownAsADay() {
        const string html = "<li><time datetime='2026-05-02T10:30:00Z'>2 May</time></li><li><time datetime='2026-06-03T08:00:00Z'>3 June</time></li>";

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Date", new DateTime(2026, 5, 2))));

        Assert.Equal(new DateTimeOffset(2026, 6, 3, 8, 0, 0, TimeSpan.Zero), Extract(html, learned).Records[1].Values["Date"]);
    }

    [Fact]
    public void LearnFromExample_SecondExampleSeparatesFieldsThatShareAValue() {
        const string html = """
            <table><tr><td>Ada</td><td>1</td><td>1</td></tr><tr><td>Grace</td><td>3</td><td>5</td></tr><tr><td>Edsger</td><td>2</td><td>8</td></tr></table>
            """;
        Dictionary<string, object?> ada = Example(("Name", "Ada"), ("Wins", 1), ("Losses", 1));

        Assert.Contains(HtmlDomExtraction.LearnFromExample(html, ada).Warnings, static warning => warning.Contains("'Wins' and 'Losses'"));
        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, new[] { ada, Example(("Name", "Grace"), ("Wins", 3), ("Losses", 5)) });

        Assert.Empty(learned.Warnings);
        HtmlDomExtractionRecord edsger = Extract(html, learned).Records[2];
        Assert.Equal(2, edsger.Values["Wins"]);
        Assert.Equal(8, edsger.Values["Losses"]);
    }

    [Fact]
    public void LearnFromExample_NamesTheFieldThatIsNotOnThePage() {
        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
            HtmlDomExtraction.LearnFromExample(Products, Example(("Title", "Desk"), ("Stock", "17 left"))));

        Assert.Contains("'17 left' for 'Stock'", exception.Message);
    }

    [Fact]
    public void LearnedRules_SurviveASavedRecipeAndReadNewContent() {
        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(Products, Example(("Title", "Desk"), ("Price", 80)), BaseUri);
        string saved = HtmlBrowserlessExtraction.SerializeRecipe(
            HtmlBrowserlessExtraction.CreateDomRecipe(learned.ItemSelector, learned.Properties, baseUri: learned.BaseUri));

        HtmlBrowserlessExtractionResult result = HtmlBrowserlessExtraction.ExtractDomRecipe(
            HtmlBrowserlessExtraction.DeserializeRecipe(saved),
            "<div class='grid'><div class='card'><h3><a href='p/9' title='Sofa'>Sofa</a></h3><span class='price'>$2,300.99</span></div></div>");

        HtmlDomExtractionRecord record = Assert.Single(result.DomReport!.Records);
        Assert.Equal("Sofa", record.Values["Title"]);
        Assert.Equal(2300.99m, record.Values["Price"]);
    }

    [Fact]
    public void LearnFromExample_FindsRecordsThatFollowManyEqualValues() {
        string html = Rows(Enumerable.Range(1, 300).Select(static number => ($"Item {number}", "1")));

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Title", "Item 250"), ("Stock", 1)));

        Assert.Equal(300, learned.ItemCount);
    }

    [Theory]
    [InlineData("12", "12.50", "7.25", 12, "12.50")]
    [InlineData("5 €", "12,50 €", "1.007,25 €", 5, "12.50")]
    [InlineData("SKU-1234", "SKU-15", "SKU-7", 1234, "15")]
    [InlineData("Pack of 3: $5.50", "Pack of 12: $9.00", "Pack of 6", 5.5, "9")]
    public void LearnFromExample_ReadsNumbersTheWayThePageWritesThem(string first, string second, string third, object example, string expected) {
        // The records after the first sixty still decide the type.
        string html = Rows(new[] { ("A", first), ("B", second), ("C", third) }
            .Concat(Enumerable.Range(0, 200).Select(number => ($"Filler {number}", first))));

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Title", "A"), ("Value", example)));

        HtmlDomExtractionReport report = Extract(html, learned);
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), Convert.ToDecimal(report.Records[1].Values["Value"], CultureInfo.InvariantCulture));
        Assert.Equal(third == "Pack of 6", report.Records[2].Values["Value"] == null);
    }

    [Fact]
    public void LearnFromExample_AcceptsAListInOneExampleAndASingleValueInAnother() {
        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(Products, new[] {
            Example(("Title", "Desk"), ("Tags", "office")), Example(("Title", "Comfortable chair"), ("Tags", new[] { "office", "seat", "sale" }))
        });

        Assert.Equal(new[] { 2, 1, 3, 0 }, Extract(Products, learned).Records.Select(static record => ((object?[])record.Values["Tags"]!).Length));
    }

    [Fact]
    public void LearnFromExample_SkipsNumbersTooLargeToRead() {
        string html = Rows(new[] { ("A", "5"), ("B", new string('9', 60)), ("C", "7") });

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Title", "A"), ("Value", 5)));

        Assert.Equal(new object?[] { 5, null, 7 }, Extract(html, learned).Records.Select(static record => record.Values["Value"]));
        Assert.Throws<InvalidOperationException>(() => HtmlDomExtraction.LearnFromExample(html, Example(("Title", "A"), ("Value", 1e300))));
    }

    [Fact]
    public void LearnFromExample_AcceptsALinkTheWayThePageWritesIt() {
        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(Products, Example(("Title", "Desk"), ("Link", "p/2")), BaseUri);

        Assert.Equal("https://shop.example/list/p/4", Extract(Products, learned).Records[3].Values["Link"]);
    }

    [Fact]
    public void LearnFromExample_ReadsNumbersGroupedWithNonbreakingSpaces() {
        const string html = "<p><b>A</b><input value='1234'></p><p><b>B</b><input value='1&#160;234'></p><p><b>C</b><input value='5&#8239;678'></p>";

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Name", "A"), ("Value", 1234)));

        Assert.Equal(new object?[] { 1234, 1234, 5678 }, Extract(html, learned).Records.Select(static record => record.Values["Value"]));
    }

    [Fact]
    public void LearnFromExample_ReadsNumbersThatStartWithTheDecimalSeparator() {
        const string html = "<p><b>A</b><i>$1.50</i></p><p><b>B</b><i>$.75</i></p><p><b>C</b><i>No.5</i></p>";

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Name", "A"), ("Price", 1.5m)));

        Assert.Equal(new object?[] { 1.5m, 0.75m, 5m }, Extract(html, learned).Records.Select(static record => record.Values["Price"]));
    }

    [Fact]
    public void LearnFromExample_KeepsADifferentBaseUrlInTheCommandForADownloadedPage() {
        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample("<p><b>A</b></p><p><b>B</b></p>", new[] { Example(("Name", "A")) },
            commandSource: new HtmlDomCommandSource { Url = new Uri("https://origin.example/list"), BaseUri = new Uri("https://cdn.example/") });

        Assert.Contains("-Url 'https://origin.example/list' -BaseUrl 'https://cdn.example/'", learned.SuggestedCommand, StringComparison.Ordinal);
    }

    [Fact]
    public void LearnFromExample_FindsTheRecordAPartialSecondExampleDescribes() {
        const string html = """
            <ul><li class="r"><b data-ordinal="9">A</b><span class="stock">1</span></li>
            <li class="r"><b data-ordinal="3">B</b><span class="stock">4</span></li>
            <li class="r"><b data-ordinal="8">C</b><span class="stock">3</span></li></ul>
            """;

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, new[] { Example(("Name", "A"), ("Stock", 1)), Example(("Stock", 3)) });

        Assert.Equal(new object?[] { 1, 4, 3 }, Extract(html, learned).Records.Select(static record => record.Values["Stock"]));
    }

    [Fact]
    public void LearnFromExample_AcceptsDifferentCasingWhenASecondExampleFitsSeveralRecords() {
        const string html = """
            <p><b>A</b><i class="tag">red</i><i class="tag">oak</i></p>
            <p><b>B</b><i class="tag">blue</i><i class="tag">ash</i></p>
            <p><b>C</b><i class="tag">blue</i><i class="tag">ash</i></p>
            """;

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html,
            new[] { Example(("Name", "A"), ("Tags", new[] { "red", "oak" })), Example(("tags", new[] { "blue", "ash" })) });

        Assert.Equal(new[] { "blue", "ash" }, (object?[])Extract(html, learned).Records[2].Values["Tags"]!);
    }

    [Fact]
    public void LearnFromExample_KeepsOneRecordWhenAnOwnerLinkRepeatsItsValues() {
        static string Package(string name, params string[] owners) => $"<li class='package'><h2>{name}</h2><p>by "
            + string.Concat(owners.Select(owner => $"<a data-id='{name}'>{owner}</a> ")) + "</p></li>";
        string html = "<ul>" + Package("Alpha", "ann") + Package("Beta", "bob", "eve") + Package("Gamma", "kim", "lee", "max") + "</ul>";

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Name", "Alpha"), ("Owner", "ann")));

        Assert.Equal(new[] { "Alpha", "Beta", "Gamma" }, Extract(html, learned).Records.Select(static record => record.Values["Name"]));
    }

    [Fact]
    public void LearnFromExample_StartsAListWhereTheExampleStarts() {
        static string Card(string name, string owner, string tags) => $"<div class='card'><h3>{name}</h3><ul><li>{owner}</li></ul><ul><li>Tags</li>{tags}</ul></div>";
        string html = Card("A", "ann", "<li><a class='tag'>x</a></li><li><a class='tag'>y</a></li><li><a class='tag'>z</a></li>")
            + Card("B", "bob", "<li><a class='tag'>w</a></li>") + Card("C", "kim", "");

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Name", "A"), ("Tags", new[] { "x", "y" })));

        Assert.Equal(new[] { "x", "y", "z" }, (object?[])Extract(html, learned).Records[0].Values["Tags"]!);
        Assert.Equal(new[] { "w" }, (object?[])Extract(html, learned).Records[1].Values["Tags"]!);
    }

    [Theory]
    [InlineData("By: ann | Updated: 12/21/2026 | Version: 1.4", "By: bob | Updated: 1/5/2027 | Version: 2.0", 1, 5)]
    [InlineData("Updated 21.12.2026", "Updated 05.01.2027", 1, 5)]
    [InlineData("Posted 21/12/2026 10:30", "Posted 05/01/2027 09:15", 1, 5)]
    [InlineData("Published December 21, 2026 by ann", "Published January 5, 2027 by bob", 1, 5)]
    [InlineData("Dodano 21 grudnia 2026", "Dodano 5 stycznia 2027", 1, 5)]
    [InlineData("Erstellt am 21. Dezember 2026", "Erstellt am 5. Januar 2027", 1, 5)]
    [InlineData("Created 1 Mar 2020, updated 21 Dec 2026", "Created 2 Mar 2020, updated 5 Jan 2027", 1, 5)]
    public void LearnFromExample_FindsDatesInsideText(string first, string second, int month, int day) {
        string html = $"<p><b>A</b><i>{first}</i></p><p><b>B</b><i>{second}</i></p>";

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Name", "A"), ("Date", new DateTime(2026, 12, 21))));

        Assert.Equal(new DateTime(2027, month, day), ((DateTimeOffset)Extract(html, learned).Records[1].Values["Date"]!).Date);
    }

    [Theory]
    [InlineData("Updated: 2027-01-05T10:30:00+02:00", 0)]
    [InlineData("Updated: 2027-01-05T08:30:00Z", 0)]
    [InlineData("Updated: 5 January 2027 08:30 GMT by bob", 0)]
    [InlineData("Updated: 2027-01-05 10:30:00.250 +0200", 250)]
    [InlineData("Updated: 2027-01-05T10:30:00.25000000+02:00", 250)]
    public void LearnFromExample_KeepsTheTimeZoneOfADateInsideText(string second, int milliseconds) {
        string html = $"<p><b>A</b><i>Updated: 2026-12-21T10:30:00+02:00</i></p><p><b>B</b><i>{second}</i></p>";

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Name", "A"), ("Date", new DateTime(2026, 12, 21))));
        IReadOnlyList<HtmlDomExtractionRecord> records = Extract(html, learned).Records;

        Assert.Equal(new DateTime(2026, 12, 21, 8, 30, 0), ((DateTimeOffset)records[0].Values["Date"]!).UtcDateTime);
        Assert.Equal(new DateTime(2027, 1, 5, 8, 30, 0, milliseconds), ((DateTimeOffset)records[1].Values["Date"]!).UtcDateTime);
    }

    [Theory]
    [InlineData("5 Mai 2027", "de-DE")]
    [InlineData("5 May 2027", null)]
    public void LearnFromExample_ReadsMonthNamesInTheLanguageOfTheOtherRecords(string second, string? culture) {
        string html = $"<p><b>A</b><i>Stand: 21 April 2026</i></p><p><b>B</b><i>Stand: {second}</i></p>";

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Name", "A"), ("Date", new DateTime(2026, 4, 21))));

        Assert.Equal(new DateTime(2027, 5, 5), ((DateTimeOffset)Extract(html, learned).Records[1].Values["Date"]!).Date);
        Assert.Equal(culture, learned.Fields.Single(static field => field.Name == "Date").Definition.Culture);
    }

    [Fact]
    public void LearnFromExample_PrefersACompleteDateAttributeToTheVisibleDay() {
        const string html = "<p><b>A</b><time datetime='2026-05-02T10:30:00Z'>Updated: 2026-05-02</time></p><p><b>B</b><time datetime='2026-05-03T11:30:00Z'>Updated: 2026-05-03</time></p>";

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Name", "A"), ("Date", new DateTime(2026, 5, 2))));

        Assert.Equal(new DateTimeOffset(2026, 5, 3, 11, 30, 0, TimeSpan.Zero), Extract(html, learned).Records[1].Values["Date"]);
    }

    [Fact]
    public void LearnFromExample_UsesTheDateOrderThatFitsEveryExample() {
        const string html = "<p><b>A</b><i>Created 05/04/2026, updated 04/05/2026</i></p><p><b>B</b><i>Created 06/04/2026, updated 25/05/2026</i></p>";

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, new[] {
            Example(("Name", "A"), ("Date", new DateTime(2026, 5, 4))), Example(("Name", "B"), ("Date", new DateTime(2026, 5, 25))) });

        Assert.Equal(new[] { 4, 25 }, Extract(html, learned).Records.Select(static record => ((DateTimeOffset)record.Values["Date"]!).Day));
    }

    [Fact]
    public void LearnFromExample_StartsAListOfRelativeLinksWhereTheExampleStarts() {
        static string Card(string name, string links) => $"<div class='card'><h3>{name}</h3><p class='nav'><a href='/x'>x</a></p><p class='files'>{links}</p></div>";
        string html = Card("A", "<a href='/a1'>1</a><a href='/a2'>2</a>") + Card("B", "<a href='/b1'>1</a>");

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Name", "A"), ("Files", new[] { "/a1", "/a2" })), BaseUri);

        Assert.Equal(new[] { "https://shop.example/b1" }, (object?[])Extract(html, learned).Records[1].Values["Files"]!);
    }

    [Fact]
    public void LearnFromExample_LetsOtherRecordsDecideTheOrderOfAnAmbiguousDate() {
        const string html = "<p><b>A</b><i>04/04/2026</i></p><p><b>B</b><i>25/04/2026</i></p><p><b>C</b><i>05/04/2026</i></p>";

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Name", "A"), ("Date", new DateTime(2026, 4, 4))));

        Assert.Equal(new[] { 4, 25, 5 }, Extract(html, learned).Records.Select(static record => ((DateTimeOffset)record.Values["Date"]!).Day));
    }

    [Theory]
    [InlineData("2.0 | beta", "2.0")]
    [InlineData("2.0 \u2013 beta", "2.0 \u2013 beta")]
    public void LearnFromExample_EndsALabelledValueAtTheSeparatorOfTheExample(string text, string expected) {
        string html = $"<p><b>A</b><i>Version: 1.4 | MIT</i></p><p><b>B</b><i>Version: {text} | MIT</i></p>";

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Name", "A"), ("Version", "1.4")));

        Assert.Equal(expected, Extract(html, learned).Records[1].Values["Version"]);
    }

    [Theory]
    [InlineData("{0}")]
    [InlineData("<span>{0}</span>")]
    public void LearnFromExample_ChoosesBetweenEqualDatesWithTheNextExample(string created) {
        string html = $"<p><b>A</b><i>Created {string.Format(created, "21 Dec 2026")}, updated 21 Dec 2026</i></p>"
            + $"<p><b>B</b><i>Created {string.Format(created, "20 Dec 2026")}, updated 5 Jan 2027</i></p>";

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, new[] {
            Example(("Name", "A"), ("Date", new DateTime(2026, 12, 21))), Example(("Name", "B"), ("Date", new DateTime(2027, 1, 5))) });

        Assert.Equal(new DateTime(2027, 1, 5), ((DateTimeOffset)Extract(html, learned).Records[1].Values["Date"]!).Date);
    }

    [Fact]
    public void LearnFromExample_FindsTheLabelAfterAnotherSeparator() {
        const string html = "<p><b>A</b><i>Version: 1.4 | MIT</i></p><p><b>B</b><i>By: bob \u2022 Version: 2.0 | Apache</i></p>";

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Name", "A"), ("Version", "1.4")));

        Assert.Equal("2.0", Extract(html, learned).Records[1].Values["Version"]);
    }

    [Fact]
    public void LearnFromExample_FindsALabelledValueBetweenOtherValues() {
        const string html = "<p><b>A</b><i>By: ann | 12 downloads | Version: 1.4.0 | MIT</i></p><p><b>B</b><i>By: bob, eve | 7 downloads | Version: 2.0.1-beta | Apache</i></p>";

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Name", "A"), ("Version", "1.4.0"), ("Downloads", 12)));

        Assert.Empty(learned.Warnings);
        Assert.Equal(new[] { "1.4.0", "2.0.1-beta" }, Extract(html, learned).Records.Select(static record => record.Values["Version"]));
    }

    [Fact]
    public void LearnFromExample_ReadsBothValuesOfAListThatShowsOneTwice() {
        const string html = "<p><b>A</b><i class='tag'>sale</i><i class='tag'>sale</i></p><p><b>B</b><i class='tag'>new</i><i class='tag'>oak</i></p>";

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Name", "A"), ("Tags", new[] { "sale", "sale" })));

        Assert.Equal(new[] { "new", "oak" }, (object?[])Extract(html, learned).Records[1].Values["Tags"]!);
    }

    [Fact]
    public void LearnFromExample_KeepsTheTypeOfEveryRecordWhenAHeaderIsLeftOut() {
        string html = "<ul><li class='r'>Header</li>" + string.Concat(Enumerable.Range(0, 203).Select(static number =>
            $"<li class='r'><h3>Item {(char)('a' + (number % 26))}{(char)('a' + (number / 26))}</h3><i>{(number == 1 ? "1.50" : "1")}</i></li>")) + "</ul>";

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Title", "Item aa"), ("Value", 1)));

        Assert.Equal(203, learned.ItemCount);
        Assert.Equal(1.5m, Extract(html, learned).Records[1].Values["Value"]);
    }

    [Fact]
    public void ExtractReport_ReadsATrailingMinusAfterAPattern() {
        HtmlDomExtractionReport report = HtmlDomExtraction.ExtractReport("<p>1,234-</p>", "p",
            new Dictionary<string, HtmlDomFieldDefinition> { ["Value"] = new() { Pattern = "^(.+)$", DataType = typeof(decimal), Culture = "en-US" } });

        Assert.Equal(-1234m, Assert.Single(report.Records).Values["Value"]);
    }

    [Fact]
    public void DiscoverSelectors_KeepsColumnsWhenOnlyAValueIsEmpty() {
        string html = "<main>" + string.Concat(Enumerable.Range(1, 3).Select(static number =>
            $"<article class='card'><h3>Title {number}</h3><a href='/a{number}'>x</a><a href='{(number == 1 ? "" : "/b" + number)}'>y</a></article>")) + "</main>";

        HtmlDomSelectorCandidate card = HtmlDomExtraction.DiscoverSelectors(html).First(static candidate => candidate.Selector.Contains("card"));

        Assert.DoesNotContain(card.Fields, static field => field.MultiplePerItem);
    }

    [Fact]
    public void LearnFromExample_IgnoresLinksThatCannotBeResolved() {
        string html = "<a href='//'>x</a><a href='http://'>y</a>" + Rows(new[] { ("A", "z"), ("B", "w") });

        Assert.Equal(2, HtmlDomExtraction.LearnFromExample(html, Example(("Title", "A"), ("Value", "z")), BaseUri).ItemCount);
    }

    [Fact]
    public void ExtractReport_ReportsAPatternThatTakesTooLong() {
        HtmlDomExtractionReport report = HtmlDomExtraction.ExtractReport($"<p>{new string('a', 60)}!</p>", "p",
            new Dictionary<string, HtmlDomFieldDefinition> { ["Value"] = new() { Pattern = "^(a+)+$" } });

        HtmlDomFieldDiagnostic field = Assert.Single(report.Fields);
        Assert.Equal(HtmlDomFieldStatus.InvalidValue, field.Status);
        Assert.Contains("'Value'", field.Error);
    }

    [Fact]
    public void LearnFromExample_JoinsRecordsThatContinueInTheNextRow() {
        const string html = """
            <table><tbody>
            <tr class="story"><td>1.</td><td><a href="/a">First</a></td></tr><tr><td><span class="score">10 points</span> <i class="line">by <a>ada</a></i></td></tr><tr class="gap"></tr>
            <tr class="story"><td>2.</td><td><a href="/b">Hiring</a></td></tr><tr><td><i class="age"><a>1 hour ago</a></i></td></tr><tr class="gap"></tr>
            <tr class="story"><td>3.</td><td><a href="/c">Third</a></td></tr><tr><td><span class="score">1 point</span> <i class="line">by <a>eve</a></i></td></tr>
            </tbody></table>
            """;

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Title", "First"), ("Points", 10), ("User", "ada")));
        IReadOnlyList<HtmlDomExtractionRecord> records = Extract(html, learned).Records;

        Assert.Equal(new object?[] { "First", "Hiring", "Third" }, records.Select(static record => record.Values["Title"]));
        // The record without points must not take them from the one that follows.
        Assert.Equal(new object?[] { 10, null, 1 }, records.Select(static record => record.Values["Points"]));
        Assert.Equal(new object?[] { "ada", null, "eve" }, records.Select(static record => record.Values["User"]));
    }

    [Fact]
    public void LearnFromExample_PairsHeadingsWithTheTextAfterThem() {
        const string html = "<body><h1>Terms</h1><h2>CSS</h2><p>Styles</p><h2>DOM</h2><h2>HTML</h2><p>Markup</p></body>";

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html,
            new[] { Example(("Term", "CSS"), ("Meaning", "Styles")), Example(("Term", "HTML"), ("Meaning", "Markup")) });

        Assert.Equal(new object?[] { "Styles", null, "Markup" }, Extract(html, learned).Records.Select(static record => record.Values["Meaning"]));
    }

    [Theory]
    [InlineData("tr class='t'", "tr class='d'", "tr")]
    [InlineData("tr class='t'", "tr", "tr")]
    public void LearnFromExample_DoesNotReadTheNextRecordWhenADetailRowIsMissing(string title, string detail, string tag) {
        string Title(string text) => $"<{title}><td>{text}</td></{tag}>";
        string Detail(string text) => $"<{detail}><td>{text}</td></{tag}>";
        string html = "<table>" + Title("Alpha") + Detail("Red") + Title("Beta") + Title("Gamma") + Detail("Blue") + Title("Delta") + Detail("Green") + "</table>";

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Title", "Alpha"), ("Colour", "Red")));

        Assert.Equal(new object?[] { "Red", null, "Blue", "Green" }, Extract(html, learned).Records.Select(static record => record.Values["Colour"]));
    }

    [Theory]
    [InlineData("<td>12</td><td class='n'>Ann</td><td>5</td>", "<td>n/a</td><td class='n'>Bob</td><td>7</td>", "<td>3</td><td class='n'>Cid</td><td>8</td>", 12)]
    [InlineData("<td class='n'>Ann</td><td><a href='/ann'>x</a><a href='/help'>h</a></td>", "<td class='n'>Bob</td><td><a>x</a><a href='/help'>h</a></td>", "<td class='n'>Cid</td><td><a href='/cid'>x</a><a href='/help'>h</a></td>", "/ann")]
    public void LearnFromExample_LeavesAnUnreadableValueEmptyInsteadOfReadingTheNextOne(string ann, string bob, string cid, object value) {
        string html = $"<table><tr>{ann}</tr><tr>{bob}</tr><tr>{cid}</tr></table>";

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Name", "Ann"), ("Value", value)));

        Assert.Equal(new[] { false, true, false }, Extract(html, learned).Records.Select(static record => record.Values["Value"] == null));
    }

    [Fact]
    public void LearnFromExample_KeepsRecordsThatOnlyHaveATitle() {
        string html = "<ul>" + string.Concat(Enumerable.Range(1, 6).Select(static number =>
            $"<li class='r'><b class='t'>T{number}</b><i class='p'>{number}.50</i><u class='s'>in {number}</u></li>")) + "<li class='r'><b class='t'>Lonely</b></li></ul>";

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Title", "T1"), ("Price", 1.5m), ("Stock", "in 1")));

        Assert.Equal("Lonely", Extract(html, learned).Records[6].Values["Title"]);
    }

    [Fact]
    public void LearnFromExample_DoesNotInventASecondRecordFromTheDetailRow() {
        const string html = "<table><tr><td>Alpha</td></tr><tr><td>5</td></tr></table>";

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Title", "Alpha"), ("Value", 5)));

        Assert.Equal("Alpha", Assert.Single(Extract(html, learned).Records).Values["Title"]);
        Assert.NotEmpty(learned.Warnings);
    }

    [Theory]
    [InlineData("user:secret@127.0.0.1:8080", "https://example.org/")]
    [InlineData("http://user:secret@127.0.0.1:8080", "https://user:secret@example.org/?token=secret")]
    public void SuggestedCommand_DoesNotContainCredentials(string proxy, string baseUrl) {
        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(Products, new[] { Example(("Title", "Desk")) },
            commandSource: new HtmlDomCommandSource { Proxy = proxy, BaseUri = new Uri(baseUrl) });

        Assert.DoesNotContain("secret", learned.SuggestedCommand);
        Assert.Contains("-Proxy $Proxy", learned.SuggestedCommand);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<tr></tr>")]
    public void LearnFromExample_CountsPlainRowsWhenNothingMarksWhereARecordStarts(string gap) {
        string html = "<table><tr><th>Book</th></tr>" + string.Join(gap, new[] { ("Emma", "$5"), ("Dune", "$7"), ("Ulysses", "$9") }
            .Select(static book => $"<tr><td>{book.Item1}</td></tr><tr><td>{book.Item2}</td></tr>")) + "</table>";

        HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(html, Example(("Title", "Emma"), ("Price", 5)));
        IReadOnlyList<HtmlDomExtractionRecord> records = Extract(html, learned).Records;

        Assert.Equal(new object?[] { "Emma", "Dune", "Ulysses" }, records.Select(static record => record.Values["Title"]));
        Assert.Equal(new object?[] { 5, 7, 9 }, records.Select(static record => record.Values["Price"]));
        Assert.Contains(learned.Warnings, static warning => warning.Contains("counting rows"));
    }

    [Theory]
    [InlineData("+ dd", "one")]
    [InlineData("+dd + dd b", "2")]
    [InlineData("+ dd + dd > b", null)]
    [InlineData("+ dd[title='a + b']::attr(title)", "a + b")]
    [InlineData("+ .\\31 a", "one")]
    [InlineData("+ dt", "")]
    [InlineData("~ dd", null)]
    [InlineData("+ dd, + dt", null)]
    [InlineData("+ [", null)]
    public void ExtractReport_ReadsFollowingSiblings(string selector, string? expected) {
        const string html = "<dl><dt>A</dt><dd class='1a' title='a + b'>one</dd><dd><i><b>2</b></i></dd></dl>";
        Dictionary<string, HtmlDomFieldDefinition> properties = new() { ["Value"] = new() { Selector = selector } };

        if (expected == null) {
            Assert.Throws<ArgumentException>(() => HtmlDomExtraction.ExtractReport(html, "dt", properties));
            Assert.Throws<ArgumentException>(() => HtmlDomExtraction.Extract(html, "dt", properties));
        } else {
            object? value = Assert.Single(HtmlDomExtraction.ExtractReport(html, "dt", properties).Records).Values["Value"];
            Assert.Equal(expected.Length == 0 ? null : expected, value);
        }
    }

    private static string Rows(IEnumerable<(string Title, string Value)> rows) =>
        "<ul>" + string.Concat(rows.Select(static row => $"<li class='p'><h3>{row.Title}</h3><i class='q'>{row.Value}</i></li>")) + "</ul>";
}
