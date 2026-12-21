using System.Globalization;
using Avalonia.Data.Converters;
using Neoray.App.ViewModels;
using Neoray.Engine.Models;
using MatchType = Neoray.Engine.Models.MatchType;

namespace Neoray.App.Converters;

/// <summary>A rule's action or match type as words in the current language.</summary>
public sealed class RuleText : IValueConverter
{
    public static readonly RuleText Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        RuleAction a => MainViewModel.RuleActionText(a),
        MatchType m => MainViewModel.RuleKindText(m),
        _ => value?.ToString(),
    };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>True when a rule's action is the one named, for pill colours.</summary>
public sealed class RuleIs : IValueConverter
{
    public static readonly RuleIs Direct = new(RuleAction.Direct);
    public static readonly RuleIs Block = new(RuleAction.Block);
    private readonly RuleAction _action;
    private RuleIs(RuleAction action) => _action = action;

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is RuleAction a && a == _action;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Any string through the language table (country names and the like).</summary>
public sealed class LocText : IValueConverter
{
    public static readonly LocText Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string s ? Neoray.App.Services.Loc.Message(s) : value;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
