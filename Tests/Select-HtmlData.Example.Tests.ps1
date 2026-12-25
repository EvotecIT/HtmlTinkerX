Describe 'Extraction by example' {
    BeforeAll {
        Import-Module (Join-Path $PSScriptRoot '../PSParseHTML.psd1') -Force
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

    It 'writes a verbose command that reads the same file' {
        $path = Join-Path $TestDrive 'page.html'
        Set-Content -Path $path -Value $Page
        $verbose = Select-HtmlData -Path $path -Example @{ Name = 'Desk'; Price = 1080.5 } -Verbose 4>&1 | Where-Object { $_ -is [System.Management.Automation.VerboseRecord] }

        $command = ($verbose.Message -join "`n") -replace '(?s)^.*?(Select-HtmlData )', '$1'
        @(& ([scriptblock]::Create($command))).Name | Should -Be 'Desk', 'Chair', 'Lamp'
    }

    It 'warns when a recipe still finds records but its saved checks fail' {
        $recipe = Join-Path $TestDrive 'checked.json'
        Export-HtmlExtractionRecipe -Path $recipe -ItemSelector '.card' -Property @{ Name = 'a'; Tag = '.tag' } -BaselineContent $Page -MinimumItemCount 3

        $changed = $Page.Replace('class="tag"', 'class="label"') -replace '(?m)^.*Lamp.*$'
        $records = Select-HtmlData -Content $changed -Recipe $recipe -WarningVariable warnings -WarningAction SilentlyContinue

        $records.Name | Should -Be 'Desk', 'Chair'
        ($warnings -join "`n") | Should -Match '2 record\(s\) found, expected 3'
        Select-HtmlData -Content $Page.Replace('class="tag"', 'class="label"') -Recipe $recipe -WarningVariable warnings -WarningAction SilentlyContinue | Out-Null
        ($warnings -join "`n") | Should -Match 'saved baseline'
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

    It 'suggests a command that joins a row with the one after it' {
        $html = '<table><tr class="top"><td>A</td></tr><tr><td><i class="n">4 votes</i></td></tr><tr class="top"><td>B</td></tr><tr><td><i class="n">7 votes</i></td></tr></table>'
        $command = (Find-HtmlSelector -Content $html -Example @{ Name = 'A'; Votes = 4 }).SuggestedCommand

        $records = @(& ([scriptblock]::Create($command)))
        $records.Name | Should -Be 'A', 'B'
        $records.Votes | Should -Be 4, 7
    }

    It 'names a property setting it does not know instead of ignoring it' {
        { Select-HtmlData -Content $Page -ItemSelector '.card' -Property @{ Price = @{ Selector = '.price'; Type = [decimal] } } } |
            Should -Throw -ExpectedMessage "*'Price'*'Type'*DataType*"
    }

    It 'warns about an unknown kind and still returns the known ones' {
        $links = Select-HtmlData -Content $Page -Kind Link, Links -WarningVariable warnings -WarningAction SilentlyContinue

        @($links).Count | Should -Be 3
        "$warnings" | Should -Match "'Links'"
    }

    It 'completes <Expected> for "<Line>"' -ForEach @(
        @{ Line = 'Select-HtmlData -Kind Open'; Expected = 'OpenGraph' }
        @{ Line = 'Select-HtmlData -Kind Link,js'; Expected = 'JsonLd' }
        @{ Line = 'Start-HtmlBrowserSession -Locale pl-'; Expected = 'pl-PL' }
        @{ Line = 'Start-HtmlBrowserSession -BrowserChannel mse'; Expected = 'msedge' }
        @{ Line = 'Select-JavaScriptAstNode -Type ImportDecl'; Expected = 'ImportDeclaration' }
    ) {
        (TabExpansion2 $Line $Line.Length).CompletionMatches.CompletionText | Should -Contain $Expected
    }

    It 'repeats the download options of Find-HtmlSelector in the suggested command' {
        $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
        $listener.Start()
        $url = "http://127.0.0.1:$($listener.LocalEndpoint.Port)/"
        $server = [powershell]::Create().AddScript({
            param($Listener, $Page)
            # The first answer is a temporary failure, so the page only arrives when RetryCount is used.
            foreach ($status in '503 Service Unavailable', '200 OK') {
                $client = $Listener.AcceptTcpClient()
                $stream = $client.GetStream()
                $reader = [System.IO.StreamReader]::new($stream)
                while ($reader.ReadLine()) { }
                $body = [System.Text.Encoding]::UTF8.GetBytes($Page)
                $head = [System.Text.Encoding]::ASCII.GetBytes("HTTP/1.1 $status`r`nContent-Type: text/html; charset=utf-8`r`nContent-Length: $($body.Length)`r`nConnection: close`r`n`r`n")
                $stream.Write($head, 0, $head.Length)
                $stream.Write($body, 0, $body.Length)
                $client.Dispose()
            }
        }).AddArgument($listener).AddArgument($Page)
        $pending = $server.BeginInvoke()
        try {
            $rules = Find-HtmlSelector -Url $url -RetryCount 2 -BrowserHeaders -Example @{ Name = 'Desk'; Price = 1080.5 }
            $rules.ItemCount | Should -Be 3
            $rules.SuggestedCommand | Should -Match '-RetryCount 2 -BrowserHeaders -ItemSelector'
            $null = $server.EndInvoke($pending)
        } finally {
            $listener.Stop()
            $server.Dispose()
        }
    }
}
