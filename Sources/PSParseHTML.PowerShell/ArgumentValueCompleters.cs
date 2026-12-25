using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Management.Automation;
using System.Management.Automation.Language;

namespace PSParseHTML.PowerShell;

/// <summary>Offers known values for a parameter that also accepts others.</summary>
public abstract class ArgumentValueCompleter : IArgumentCompleter {
    /// <summary>Values to offer, in the order they are shown.</summary>
    protected abstract IEnumerable<string> GetValues();

    /// <inheritdoc />
    public IEnumerable<CompletionResult> CompleteArgument(
        string commandName, string parameterName, string wordToComplete, CommandAst commandAst, IDictionary fakeBoundParameters) {
        string typed = (wordToComplete ?? string.Empty).Trim('\'', '"');
        return GetValues()
            .Where(value => value.StartsWith(typed, StringComparison.OrdinalIgnoreCase))
            .Select(static value => new CompletionResult(value, value, CompletionResultType.ParameterValue, value));
    }
}

/// <summary>Completes the data families of Select-HtmlData.</summary>
public sealed class HtmlDataKindCompleter : ArgumentValueCompleter {
    internal static readonly string[] Kinds = {
        "JsonLd", "Microdata", "OpenGraph", "Meta", "HeadLink", "AppState", "ScriptData", "Token", "Form", "Link", "Asset"
    };

    /// <inheritdoc />
    protected override IEnumerable<string> GetValues() => Kinds;
}

/// <summary>Completes installed-browser channels.</summary>
public sealed class BrowserChannelCompleter : ArgumentValueCompleter {
    /// <inheritdoc />
    protected override IEnumerable<string> GetValues() => new[] {
        "chrome", "msedge", "chromium", "chrome-beta", "chrome-dev", "chrome-canary", "msedge-beta", "msedge-dev", "msedge-canary"
    };
}

/// <summary>Completes keys and common key chords.</summary>
public sealed class BrowserKeyCompleter : ArgumentValueCompleter {
    /// <inheritdoc />
    protected override IEnumerable<string> GetValues() => new[] {
        "Enter", "Tab", "Shift+Tab", "Escape", "Backspace", "Delete", "Space", "ArrowUp", "ArrowDown", "ArrowLeft", "ArrowRight",
        "Home", "End", "PageUp", "PageDown", "Insert", "Control+A", "Control+C", "Control+V", "Control+X", "Control+Z",
        "ControlOrMeta+A", "ControlOrMeta+C", "ControlOrMeta+V"
    }.Concat(Enumerable.Range(1, 12).Select(static number => "F" + number));
}

/// <summary>Completes language and region names such as pl-PL.</summary>
public sealed class LocaleCompleter : ArgumentValueCompleter {
    /// <inheritdoc />
    protected override IEnumerable<string> GetValues() => CultureInfo.GetCultures(CultureTypes.SpecificCultures)
        .Select(static culture => culture.Name)
        .Where(static name => name.Length > 0)
        .OrderBy(static name => name, StringComparer.OrdinalIgnoreCase);
}

/// <summary>Completes JavaScript syntax tree node types.</summary>
public sealed class JavaScriptNodeTypeCompleter : ArgumentValueCompleter {
    /// <inheritdoc />
    protected override IEnumerable<string> GetValues() => typeof(Acornima.Ast.Node).Assembly.GetExportedTypes()
        .Where(static type => !type.IsAbstract && !type.IsGenericType && typeof(Acornima.Ast.Node).IsAssignableFrom(type))
        .Select(static type => type.Name)
        .OrderBy(static name => name, StringComparer.Ordinal);
}
