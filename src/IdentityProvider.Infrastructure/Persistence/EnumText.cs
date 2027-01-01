using System.Text.Json;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace IdentityProvider.Infrastructure.Persistence;

/// <summary>Maps enums to the snake_case text stored in the database.</summary>
internal static class EnumText<TEnum> where TEnum : struct, Enum
{
    private static readonly Dictionary<TEnum, string> Names = Enum.GetValues<TEnum>()
        .ToDictionary(value => value, value => JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString()));

    private static readonly Dictionary<string, TEnum> Values = Names.ToDictionary(pair => pair.Value, pair => pair.Key);

    /// <summary>The known values, as a list for a SQL condition.</summary>
    public static string SqlList => string.Join(", ", Names.Values.Select(name => $"'{name}'"));

    public static string ToText(TEnum value) => Names[value];

    public static TEnum FromText(string text) => Values[text];
}

internal sealed class EnumTextConverter<TEnum>() : ValueConverter<TEnum, string>(
    value => EnumText<TEnum>.ToText(value),
    text => EnumText<TEnum>.FromText(text))
    where TEnum : struct, Enum;
