Describe 'Extraction by example' {
    BeforeAll {
        Import-Module (Join-Path $PSScriptRoot '..' 'PSParseHTML.psd1') -Force
        $Page = @'
<div class="grid">
  <div class="card"><h3><a href="/p/1">Desk</a></h3><span class="price">$1,080.50</span><i class="tag">oak</i><i class="tag">office</i></div>
  <div class="card"><h3><a href="/p/2">Chair</a></h3><span class="price">$45.00</span><i class="tag">steel</i></div>
  <div class="card"><h3><a href="/p/3">Lamp</a></h3><span class="price">$19.99</span><i class="tag">led</i><i class="tag">black</i><i class="tag">usb</i></div>
</div>
'@
    }

    It 'returns typed records for the whole page from one example' {
        $records = @($Page | Select-HtmlData -Example @{ Name = 'Desk'; Price = 1080.5 })

        $records.Name | Should -Be 'Desk', 'Chair', 'Lamp'
        $records[1].Price | Should -Be 45
        $records[1].Price | Should -BeOfType [decimal]
    }

    It 'replays an exported example and says where the items went after a redesign' {
        $recipe = Join-Path $TestDrive 'products.json'
        Find-HtmlSelector -Content $Page -Example @{ Name = 'Desk'; Price = 1080.5 } | Export-HtmlExtractionRecipe -Path $recipe -BaselineContent $Page

        $next = $Page.Replace('Chair', 'Sofa')
        (Select-HtmlData -Content $next -Recipe $recipe).Name | Should -Be 'Desk', 'Sofa', 'Lamp'

        $redesign = $Page.Replace('"card"', '"tile"')
        Select-HtmlData -Content $redesign -Recipe $recipe -WarningVariable warnings -WarningAction SilentlyContinue | Should -BeNullOrEmpty
        ($warnings -join "`n") | Should -Match 'div\.tile'
    }

    It 'suggests a command that returns every value of a repeated field' {
        $candidate = Find-HtmlSelector -Content $Page | Where-Object Selector -EQ 'div.card'
        $html = $Page
        $records = @(& ([scriptblock]::Create($candidate.SuggestedCommand)))

        $tags = $candidate.Fields | Where-Object Selector -EQ 'i.tag'
        $tags.MultiplePerItem | Should -BeTrue
        $records[2].($tags.Name) | Should -Be 'led', 'black', 'usb'
        $html | Should -Not -BeNullOrEmpty
    }

    It 'keeps typographic quotes from the page inside the suggested command strings' {
        $quote = [char] 0x2019
        $name = "a$quote+`$(`$global:SuggestedCommandEscaped=1)+${quote}b"
        $html = '<ul>' + (1..3 | ForEach-Object { "<li class=`"row`"><span name=`"$name`">Item $_</span><a href=`"/p/$_`">Open</a></li>" }) + '</ul>'
        $global:SuggestedCommandEscaped = 0
        try {
            $candidate = Find-HtmlSelector -Content $html | Select-Object -First 1
            $candidate.SuggestedCommand | Should -Match 'SuggestedCommandEscaped'
            $null = & ([scriptblock]::Create($candidate.SuggestedCommand))
            $global:SuggestedCommandEscaped | Should -Be 0
        } finally {
            Remove-Variable -Name SuggestedCommandEscaped -Scope Global
        }
    }

    It 'shows a parsed document as a short table' {
        $lines = ($Page | ConvertFrom-Html | Out-String).Trim() -split "`n"

        $lines.Count | Should -BeLessThan 10
        $lines[0] | Should -Match 'Text'
    }
}
