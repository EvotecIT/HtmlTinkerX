Import-Module "$PSScriptRoot/../PSParseHTML.psd1" -Force

$html = @'
<main>
  <article class="product"><h2><a href="/p/1">Desk</a></h2><span class="price">$120.00</span><p class="availability">In stock (4 available)</p></article>
  <article class="product"><h2><a href="/p/2">Chair</a></h2><span class="price">$45.50</span><p class="availability">In stock (12 available)</p></article>
  <article class="product"><h2><a href="/p/3">Lamp</a></h2><span class="price">$19.99</span><p class="availability">Sold out</p></article>
</main>
'@

# One visible record is enough to get all of them, with typed prices
Select-HtmlData -Content $html -Example @{ Title = 'Desk'; Price = 120 } | Format-Table

# Look at the rules, then save them together with the accepted page structure
$rules = Find-HtmlSelector -Content $html -Example @{ Title = 'Desk'; Price = 120 }
$rules.Fields | Format-Table
$recipePath = Join-Path ([System.IO.Path]::GetTempPath()) 'psparsehtml-products.json'
$rules | Export-HtmlExtractionRecipe -Path $recipePath -BaselineContent $html

# The recipe reads later versions of the page, and a redesign reports where the items moved
Select-HtmlData -Content $html.Replace('Lamp', 'Shelf') -Recipe $recipePath | Format-Table
Select-HtmlData -Content $html.Replace('class="product"', 'class="tile"') -Recipe $recipePath

# Keep only a part of the text
Select-HtmlData -Content $html -ItemSelector 'article' -Property @{
    Title = 'h2'
    Stock = @{ Selector = '.availability'; Pattern = '(\d+) available'; DataType = [int] }
} | Format-Table

Remove-Item -LiteralPath $recipePath
