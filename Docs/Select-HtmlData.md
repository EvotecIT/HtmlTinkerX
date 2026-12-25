---
external help file: PSParseHTML-help.xml
Module Name: PSParseHTML
online version: https://github.com/EvotecIT/HtmlTinkerX
schema: 2.0.0
---
# Select-HtmlData
## SYNOPSIS
Selects normalized structured data, links, assets, tokens, forms, and app state from HTML.

## SYNTAX
### Node (Default)
```powershell
Select-HtmlData [-HtmlNode] <Object> [-Kind <string[]>] [-ItemSelector <string>] [-Property <IDictionary>] [-Example <IDictionary[]>] [-Recipe <string>] [-AsExtractionReport] [-MinimumItemCount <Int32>] [-MaximumItemCount <Int32>] [-BaseUrl <uri>] [-Proxy <string[]>] [-ProxyCredential <pscredential>] [<CommonParameters>]
```

### Content
```powershell
Select-HtmlData -Content <string> [-Kind <string[]>] [-ItemSelector <string>] [-Property <IDictionary>] [-Example <IDictionary[]>] [-Recipe <string>] [-AsExtractionReport] [-MinimumItemCount <Int32>] [-MaximumItemCount <Int32>] [-BaseUrl <uri>] [-Proxy <string[]>] [-ProxyCredential <pscredential>] [<CommonParameters>]
```

### File
```powershell
Select-HtmlData -Path <string> [-Kind <string[]>] [-ItemSelector <string>] [-Property <IDictionary>] [-Example <IDictionary[]>] [-Recipe <string>] [-AsExtractionReport] [-MinimumItemCount <Int32>] [-MaximumItemCount <Int32>] [-BaseUrl <uri>] [-Proxy <string[]>] [-ProxyCredential <pscredential>] [<CommonParameters>]
```

### Url
```powershell
Select-HtmlData -Url <uri> [-Kind <string[]>] [-ItemSelector <string>] [-Property <IDictionary>] [-Example <IDictionary[]>] [-Recipe <string>] [-AsExtractionReport] [-MinimumItemCount <Int32>] [-MaximumItemCount <Int32>] [-BaseUrl <uri>] [-UserAgent <string>] [-Header <hashtable>] [-Proxy <string[]>] [-ProxyCredential <pscredential>] [-RetryCount <int>] [-BrowserHeaders] [-RenderWhenBlocked] [-ResumeInBrowser] [-ResumeTimeoutSeconds <int>] [-CdpEndpointUrl <string>] [-ReplayCache <string>] [<CommonParameters>]
```

## DESCRIPTION
Selects normalized structured data, links, assets, tokens, forms, and app state from HTML.

## EXAMPLES

### EXAMPLE 1
```powershell
Select-HtmlData -Url https://books.toscrape.com -Example @{
    Title = 'A Light in the Attic'
    Price = 51.77
}
```

The values identify one record on the page. Every similar record is returned. Price is a decimal because the example is a number.

### EXAMPLE 2
```powershell
Find-HtmlSelector -Url $url -Example @{ Title = 'A Light in the Attic'; Price = 51.77 } | Export-HtmlExtractionRecipe -Path .\books.json
Select-HtmlData -Url $url -Recipe .\books.json
```


### EXAMPLE 3
```powershell
Select-HtmlData -Url https://example.org -BaseUrl https://example.org
```


### EXAMPLE 4
```powershell
Select-HtmlData -Content $html -Kind JsonLd,OpenGraph,Meta,Microdata
```


### EXAMPLE 5
```powershell
Select-HtmlNode -Content $html -XPath '//head' | Select-HtmlData -Kind HeadLink,Meta
```


### EXAMPLE 6
```powershell
Select-HtmlData -Url https://example.org/products -ItemSelector '.product-card' -Property @{
    Name = '.product-title'
    Price = '.product-price'
    Link = 'a::attr(href)'
}
```


### EXAMPLE 7
```powershell
Select-HtmlData -Content $html -ItemSelector '.product-card' -Property @{
    Name = @{ Selector = '.product-title'; Required = $true; TreatEmptyAsMissing = $true }
    Price = @{ Selector = '.product-price'; DataType = [decimal]; Culture = 'pl-PL' }
}
```

Price values such as 1234,50 become decimal values. Invalid prices and missing names raise an error identifying the field and item.

### EXAMPLE 8
```powershell
$report = Select-HtmlData -Content $html -ItemSelector '.product-card' -Property @{
    Name = @{ Selector = '.product-title'; Required = $true }
    Price = @{ Selector = '.product-price'; DataType = [decimal]; MaximumValueCount = 1 }
} -AsExtractionReport -MinimumItemCount 1
$report.IsValid
$report.Fields
```

Missing required fields, invalid values, and count changes are reported. Inspect IsValid before accepting Records; fields with data errors contain null.

## PARAMETERS

### -AsExtractionReport
Return a single extraction report with records, selector provenance, and field quality checks. Requires Example, Recipe, or ItemSelector and Property.

```yaml
Type: SwitchParameter
Parameter Sets: Node, Content, File, Url
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -BaseUrl
Base URL used to resolve relative links and assets. Defaults to Url when downloading.

```yaml
Type: Uri
Parameter Sets: Node, Content, File, Url
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -BrowserHeaders
Sends a consistent set of browser headers: User-Agent, Accept, Accept-Language and client hints. With RenderWhenBlocked or ResumeInBrowser they are read from that browser, so the HTTP requests and the browser present one identity; otherwise they describe an ordinary desktop Chrome. Cannot be combined with UserAgent, or with Header values for the headers it sets.

```yaml
Type: SwitchParameter
Parameter Sets: Url
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -CdpEndpointUrl
Chrome DevTools Protocol endpoint of your own running Chrome, used by RenderWhenBlocked and ResumeInBrowser instead of a launched browser.

```yaml
Type: String
Parameter Sets: Url
Aliases: CdpEndpoint, RemoteDebuggingUrl
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Content
HTML content to inspect.

```yaml
Type: String
Parameter Sets: Content
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: True (ByValue, ByPropertyName)
Accept wildcard characters: False
```

### -Example
One record you can see on the page, as field names and values. The matching elements are found for you and every
similar record is returned. Text, numbers, dates and URLs are supported; numbers and dates are returned as such.
An array returns every value of a field, such as tags. Give a second record when one value appears in several places.

```yaml
Type: IDictionary[]
Parameter Sets: Node, Content, File, Url
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Header
Additional or replacement HTTP headers used when downloading Url.

```yaml
Type: Hashtable
Parameter Sets: Url
Aliases: Headers
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -HtmlNode
HtmlAgilityPack node or document to inspect.

```yaml
Type: Object
Parameter Sets: Node
Aliases: Node, InputObject
Possible values:

Required: True
Position: 0
Default value: None
Accept pipeline input: True (ByValue)
Accept wildcard characters: False
```

### -ItemSelector
CSS selector matching each repeated item to convert into a PowerShell object.

```yaml
Type: String
Parameter Sets: Node, Content, File, Url
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Kind
Data families to include. Supported values include JsonLd, Microdata, OpenGraph, Meta, HeadLink, AppState, ScriptData, Token, Form, Link, and Asset.

```yaml
Type: String[]
Parameter Sets: Node, Content, File, Url
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -MaximumItemCount
Maximum acceptable item count in an extraction report. Requires AsExtractionReport.

```yaml
Type: Int32
Parameter Sets: Node, Content, File, Url
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -MinimumItemCount
Minimum acceptable item count in an extraction report. Requires AsExtractionReport.

```yaml
Type: Int32
Parameter Sets: Node, Content, File, Url
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Path
Path to an HTML file.

```yaml
Type: String
Parameter Sets: File
Aliases: File
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Property
Property-to-selector map used with ItemSelector.
String values read trimmed text; a selector ending in ::text reads the element's own text and
::attr(name) reads an attribute, for example 'a::attr(href)'. A selector starting with + reads from the item's next sibling,
for example '+ tr .score'. Hashtable values can specify Selector, Attribute,
ValueKind, All, Required, DefaultValue, ResolveUrl, Pattern, DataType, Culture, TreatEmptyAsMissing,
MinimumValueCount, or MaximumValueCount.
Pattern is a regular expression applied before conversion; its first group, or the whole match, is kept.
DataType accepts [string], [int], [long], [decimal], [bool], [DateTimeOffset], or an enum type.
Conversion uses invariant culture by default; Culture can specify a name such as pl-PL.
Required fields throw when missing. Invalid typed values report the property and item index.

```yaml
Type: IDictionary
Parameter Sets: Node, Content, File, Url
Aliases: Properties, Field, Fields
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Proxy
Proxy server address used when downloading by URL. Give several to send each attempt through the next one.

```yaml
Type: String[]
Parameter Sets: Node, Content, File, Url
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ProxyCredential
Credentials used with the proxy server.

```yaml
Type: PSCredential
Parameter Sets: Node, Content, File, Url
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Recipe
Path to a saved DOM extraction recipe to run against this page.

```yaml
Type: String
Parameter Sets: Node, Content, File, Url
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -RenderWhenBlocked
Renders the page in a headless browser, through the first proxy, when a Cloudflare challenge or a recognised CDN block page is returned.

```yaml
Type: SwitchParameter
Parameter Sets: Url
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ReplayCache
Directory of a development cache that stores whole responses and replays them without fetching the site again. Requests with cookies, credentials or custom headers are not cached. Not for production reads: stored responses never expire.

```yaml
Type: String
Parameter Sets: Url
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ResumeInBrowser
When the site challenges or blocks the request, opens the page in a visible browser so you can complete what the site asks, then continues with that browser's cookies for the site. Nothing is solved automatically. Combine with BrowserHeaders so the cookies are used with the browser's own identity.

```yaml
Type: SwitchParameter
Parameter Sets: Url
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ResumeTimeoutSeconds
Seconds ResumeInBrowser waits for you before the request fails as blocked.

```yaml
Type: Int32
Parameter Sets: Url
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -RetryCount
Retries after a transient status (408, 429, 500, 502, 503, 504) or a dropped connection, honouring Retry-After up to 30 seconds. Defaults to 1 with BrowserHeaders, RenderWhenBlocked, ResumeInBrowser or several proxies, otherwise 0.

```yaml
Type: Int32
Parameter Sets: Url
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Url
URL of an HTML page to download and inspect.

```yaml
Type: Uri
Parameter Sets: Url
Aliases: Uri
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -UserAgent
User-Agent header used when downloading Url.

```yaml
Type: String
Parameter Sets: Url
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### CommonParameters
This cmdlet supports the common parameters: -Debug, -ErrorAction, -ErrorVariable, -InformationAction, -InformationVariable, -OutVariable, -OutBuffer, -PipelineVariable, -Verbose, -WarningAction, and -WarningVariable. For more information, see [about_CommonParameters](http://go.microsoft.com/fwlink/?LinkID=113216).

## INPUTS

- `System.String`
- `System.Object`

## OUTPUTS

- `HtmlTinkerX.HtmlDataItem`
- `System.Management.Automation.PSObject`
- `HtmlTinkerX.HtmlDomExtractionReport`

## RELATED LINKS

- None
