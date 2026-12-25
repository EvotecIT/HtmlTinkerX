Describe 'Packaged AssemblyLoadContext conflict isolation' {
    It 'ships the view and type files that the manifest loads' {
        $packagedModule = Join-Path $PSScriptRoot '../Artefacts/Unpacked/Modules/PSParseHTML'
        if (-not (Test-Path -LiteralPath $packagedModule)) {
            Set-ItResult -Skipped -Because 'the packaged module is required'
            return
        }

        $manifest = Import-PowerShellDataFile (Join-Path $packagedModule 'PSParseHTML.psd1')
        $files = @($manifest.FormatsToProcess) + @($manifest.TypesToProcess)
        $files | Should -Be 'PSParseHTML.Format.ps1xml', 'PSParseHTML.Types.ps1xml'
        $files | ForEach-Object { Join-Path $packagedModule $_ | Should -Exist }
    }

    It 'loads after TextMate and PwshSpectreConsole without sharing the default ALC' {
        $packagedModuleRoot = Join-Path $PSScriptRoot '..\Artefacts\Unpacked\Modules'
        $packagedModule = Join-Path $packagedModuleRoot 'PSParseHTML'
        $packagedLoader = Join-Path $packagedModule 'Lib\Core\PSParseHTML.ModuleLoadContext.dll'
        $hasConflictModules = (Get-Module -ListAvailable -Name TextMate | Where-Object Version -eq '0.2.1') -and
            (Get-Module -ListAvailable -Name PwshSpectreConsole | Where-Object Version -eq '2.6.3')
        if ($PSVersionTable.PSEdition -ne 'Core' -or -not (Test-Path -LiteralPath $packagedLoader) -or -not $hasConflictModules) {
            Set-ItResult -Skipped -Because 'packaged Core artifact and conflict modules are required'
            return
        }

        $moduleRootLiteral = $packagedModuleRoot.Replace("'", "''")
        $script = @"
`$ErrorActionPreference = 'Stop'
`$WarningPreference = 'SilentlyContinue'
`$moduleRoot = '$moduleRootLiteral'
`$env:PSModulePath = `$moduleRoot + [IO.Path]::PathSeparator + `$env:PSModulePath

Import-Module TextMate -RequiredVersion 0.2.1 -Force
Import-Module PwshSpectreConsole -RequiredVersion 2.6.3 -Force
`$textMateBefore = (Get-Command Get-TextMateGrammar -ErrorAction Stop).Count
`$spectreBefore = (Get-Command Get-SpectreColors -ErrorAction Stop).Count

Import-Module PSParseHTML -Force
`$table = ConvertFrom-HtmlTable -Content '<table><tr><th>Name</th></tr><tr><td>42</td></tr></table>' -Engine AngleSharp
`$doc = ConvertFrom-HTML -Content '<main><a href="/reports/42" data-kind="report">Report &amp; Status</a></main>'
`$link = `$doc | Select-HtmlNode -Tag a -AttributeName data-kind -AttributeValue report -Single
`$href = `$link | Select-HtmlAttributeValue -AttributeName href
`$text = `$link | Select-HtmlInnerText -DeEntitize
`$variable = ConvertFrom-JavaScriptAst -Content 'const reportToken = "abc";' | Select-JavaScriptVariable -Name reportToken
`$objectExpression = ConvertFrom-JavaScriptAst -Content 'const settings = { apiKey: "abc" };' | Select-JavaScriptAstNode -Type ObjectExpression | Select-Object -First 1
`$htmlNodeAccelerator = [HtmlAgilityPack.HtmlNode].FullName
`$htmlNodeTypeAccelerator = [HtmlAgilityPack.HtmlNodeType].FullName
`$acornimaScriptAccelerator = [Acornima.Ast.Script].FullName
`$routeFulfillOptionsAccelerator = [Microsoft.Playwright.RouteFulfillOptions].FullName
`$command = Get-Command ConvertFrom-HtmlTable -ErrorAction Stop
`$commandAssembly = `$command.ImplementingType.Assembly
`$commandAlc = [System.Runtime.Loader.AssemblyLoadContext]::GetLoadContext(`$commandAssembly)
`$loadedAssemblies = [System.Runtime.Loader.AssemblyLoadContext]::All |
    ForEach-Object {
        `$alc = `$_
        foreach (`$assembly in `$alc.Assemblies) {
            if (`$assembly.GetName().Name -in @('PSParseHTML.PowerShell', 'HtmlTinkerX', 'ChartForgeX', 'Spectre.Console')) {
                [pscustomobject]@{
                    Assembly = `$assembly.GetName().Name
                    Version = `$assembly.GetName().Version.ToString()
                    ALC = `$alc.Name
                    IsDefault = [object]::ReferenceEquals(`$alc, [System.Runtime.Loader.AssemblyLoadContext]::Default)
                }
            }
        }
    }

[pscustomobject]@{
    TextMateCommandBefore = `$textMateBefore
    SpectreCommandBefore = `$spectreBefore
    TextMateCommandAfter = (Get-Command Get-TextMateGrammar -ErrorAction Stop).Count
    SpectreCommandAfter = (Get-Command Get-SpectreColors -ErrorAction Stop).Count
    TableValue = `$table.Name
    ConvertFromHtmlTableAssembly = `$commandAssembly.Location
    ConvertFromHtmlTableALC = `$commandAlc.Name
    ConvertFromHtmlTableALCIsDefault = [object]::ReferenceEquals(`$commandAlc, [System.Runtime.Loader.AssemblyLoadContext]::Default)
    SelectedHref = `$href
    SelectedText = `$text
    JavaScriptVariableName = `$variable.Name
    JavaScriptVariableValue = `$variable.Value
    JavaScriptAstNodeType = `$objectExpression.TypeText
    HtmlNodeAccelerator = `$htmlNodeAccelerator
    HtmlNodeTypeAccelerator = `$htmlNodeTypeAccelerator
    AcornimaScriptAccelerator = `$acornimaScriptAccelerator
    RouteFulfillOptionsAccelerator = `$routeFulfillOptionsAccelerator
    LoadedAssemblies = @(`$loadedAssemblies)
} | ConvertTo-Json -Depth 6 -Compress
"@
        $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($script))
        $output = pwsh -NoProfile -ExecutionPolicy Bypass -EncodedCommand $encoded 2>&1
        $LASTEXITCODE | Should -Be 0 -Because ($output -join [Environment]::NewLine)

        $json = $output | Where-Object { $_ -is [string] -and $_.TrimStart().StartsWith('{') } | Select-Object -Last 1
        $json | Should -Not -BeNullOrEmpty -Because ($output -join [Environment]::NewLine)
        $result = $json | ConvertFrom-Json

        $result.TextMateCommandBefore | Should -BeGreaterOrEqual 1
        $result.SpectreCommandBefore | Should -BeGreaterOrEqual 1
        $result.TextMateCommandAfter | Should -BeGreaterOrEqual 1
        $result.SpectreCommandAfter | Should -BeGreaterOrEqual 1
        $result.TableValue | Should -Be '42'
        $result.SelectedHref | Should -Be '/reports/42'
        $result.SelectedText | Should -Be 'Report & Status'
        $result.JavaScriptVariableName | Should -Be 'reportToken'
        $result.JavaScriptVariableValue | Should -Be 'abc'
        $result.JavaScriptAstNodeType | Should -Be 'ObjectExpression'
        $result.HtmlNodeAccelerator | Should -Be 'HtmlAgilityPack.HtmlNode'
        $result.HtmlNodeTypeAccelerator | Should -Be 'HtmlAgilityPack.HtmlNodeType'
        $result.AcornimaScriptAccelerator | Should -Be 'Acornima.Ast.Script'
        $result.RouteFulfillOptionsAccelerator | Should -Be 'Microsoft.Playwright.RouteFulfillOptions'
        $result.ConvertFromHtmlTableAssembly | Should -BeLike '*\Artefacts\Unpacked\Modules\PSParseHTML\Lib\Core\PSParseHTML.PowerShell.dll'
        $result.ConvertFromHtmlTableALC | Should -Be 'PSParseHTML'
        $result.ConvertFromHtmlTableALCIsDefault | Should -BeFalse

        $loadedAssemblies = @($result.LoadedAssemblies)
        $psParseHtmlAssembly = $loadedAssemblies | Where-Object Assembly -eq 'PSParseHTML.PowerShell' | Select-Object -First 1
        $htmlTinkerXAssembly = $loadedAssemblies | Where-Object Assembly -eq 'HtmlTinkerX' | Select-Object -First 1
        $spectreAssembly = $loadedAssemblies | Where-Object Assembly -eq 'Spectre.Console' | Select-Object -First 1

        $psParseHtmlAssembly.ALC | Should -Be 'PSParseHTML'
        $psParseHtmlAssembly.IsDefault | Should -BeFalse
        $htmlTinkerXAssembly.ALC | Should -Be 'PSParseHTML'
        $htmlTinkerXAssembly.IsDefault | Should -BeFalse
        $spectreAssembly.IsDefault | Should -BeTrue
    }
}
