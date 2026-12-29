using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace PGG.ApiStarter.Core.Data;

/// <summary>
/// Paired EF Core <see cref="ValueConverter{TModel, TProvider}"/> and <see cref="ValueComparer{T}"/>
/// factory for storing <see cref="List{T}"/> values as JSON columns without change-tracker blind spots.
/// </summary>
public static class JsonCollectionConverter
{
    /// <summary>
    /// Creates an AOT/trim-safe <see cref="ValueConverter{TModel, TProvider}"/> backed by source-generated <paramref name="jsonTypeInfo"/>.
    /// </summary>
    public static ValueConverter<List<T>, string> CreateConverter<T>(JsonTypeInfo<List<T>> jsonTypeInfo)
    {
        ArgumentNullException.ThrowIfNull(jsonTypeInfo);

        return new ValueConverter<List<T>, string>(
            v => JsonSerializer.Serialize(v ?? new List<T>(), jsonTypeInfo),
            v => string.IsNullOrWhiteSpace(v)
                ? new List<T>()
                : JsonSerializer.Deserialize(v, jsonTypeInfo) ?? new List<T>());
    }

    /// <summary>
    /// Creates a reflection-based <see cref="ValueConverter{TModel, TProvider}"/>.
    /// Prefer <see cref="CreateConverter{T}(JsonTypeInfo{List{T}})"/> for NativeAOT or trimmed deployments.
    /// </summary>
    [RequiresUnreferencedCode("JSON serialization via reflection may break when trimming. Use CreateConverter<T>(JsonTypeInfo<List<T>>) instead.")]
    [RequiresDynamicCode("JSON serialization via reflection requires dynamic code generation. Use CreateConverter<T>(JsonTypeInfo<List<T>>) instead.")]
    public static ValueConverter<List<T>, string> CreateReflectionConverter<T>(JsonSerializerOptions? options = null)
    {
        return new ValueConverter<List<T>, string>(
            v => JsonSerializer.Serialize(v ?? new List<T>(), options),
            v => string.IsNullOrWhiteSpace(v)
                ? new List<T>()
                : JsonSerializer.Deserialize<List<T>>(v, options) ?? new List<T>());
    }

    /// <summary>
    /// Creates a <see cref="ValueComparer{T}"/> that compares elements in order and snapshots via shallow list copy.
    /// </summary>
    /// <remarks>
    /// Immutable element types (such as <see cref="string"/>, primitives, or positional records) are tracked accurately.
    /// Mutable reference elements share references in the snapshot; prefer immutable element types.
    /// </remarks>
    public static ValueComparer<List<T>> CreateComparer<T>(IEqualityComparer<T>? elementComparer = null)
    {
        IEqualityComparer<T> comparer = elementComparer ?? EqualityComparer<T>.Default;
        return new ValueComparer<List<T>>(
            (a, b) => AreEqual(a, b, comparer),
            v => ComputeHashCode(v, comparer),
            v => v == null ? new List<T>() : new List<T>(v));
    }

    private static bool AreEqual<T>(List<T>? a, List<T>? b, IEqualityComparer<T> comparer)
    {
        if (ReferenceEquals(a, b))
            return true;
        if (a is null || b is null || a.Count != b.Count)
            return false;

        for (int i = 0; i < a.Count; i++)
        {
            if (!comparer.Equals(a[i], b[i]))
                return false;
        }

        return true;
    }

    private static int ComputeHashCode<T>(List<T>? values, IEqualityComparer<T> comparer)
    {
        if (values is null)
            return 0;

        HashCode hash = new();
        for (int i = 0; i < values.Count; i++)
        {
            T item = values[i];
            hash.Add(item is null ? 0 : comparer.GetHashCode(item));
        }

        return hash.ToHashCode();
    }
}

/// <summary>EF Core model-builder extensions for JSON-backed collection columns.</summary>
public static class JsonCollectionPropertyBuilderExtensions
{
    /// <summary>
    /// Configures a <see cref="List{T}"/> property with a paired source-generated JSON converter and comparer (AOT/trim-safe).
    /// </summary>
    public static PropertyBuilder<List<T>> HasJsonCollectionConversion<T>(
        this PropertyBuilder<List<T>> propertyBuilder,
        JsonTypeInfo<List<T>> jsonTypeInfo,
        IEqualityComparer<T>? elementComparer = null)
    {
        ArgumentNullException.ThrowIfNull(propertyBuilder);
        ArgumentNullException.ThrowIfNull(jsonTypeInfo);

        return propertyBuilder.HasConversion(
            JsonCollectionConverter.CreateConverter(jsonTypeInfo),
            JsonCollectionConverter.CreateComparer(elementComparer));
    }

    /// <summary>
    /// Configures a <see cref="List{T}"/> property with a paired reflection-based JSON converter and comparer.
    /// Prefer the <see cref="JsonTypeInfo{T}"/> overload for NativeAOT or trimmed deployments.
    /// </summary>
    [RequiresUnreferencedCode("JSON serialization via reflection may break when trimming. Use the JsonTypeInfo<List<T>> overload instead.")]
    [RequiresDynamicCode("JSON serialization via reflection requires dynamic code generation. Use the JsonTypeInfo<List<T>> overload instead.")]
    public static PropertyBuilder<List<T>> HasJsonCollectionConversion<T>(
        this PropertyBuilder<List<T>> propertyBuilder,
        JsonSerializerOptions? options = null,
        IEqualityComparer<T>? elementComparer = null)
    {
        ArgumentNullException.ThrowIfNull(propertyBuilder);

        return propertyBuilder.HasConversion(
            JsonCollectionConverter.CreateReflectionConverter<T>(options),
            JsonCollectionConverter.CreateComparer(elementComparer));
    }
}
