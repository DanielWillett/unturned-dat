using System;
using System.Collections.Generic;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Spec;

namespace UnturnedDat.Data.Types;

/// <summary>
/// Base interface for a type which provides auto-complete results for values, lists, or keys.
/// </summary>
/// <remarks>Don't implement directly, instead implement <see cref="IValueAutoCompleteProvider"/>, <see cref="IListValueAutoCompleteProvider"/>, and/or <see cref="IDictionaryAutoCompleteProvider"/>.</remarks>
public interface IAutoCompleteProvider;

/// <summary>
/// An <see cref="IAutoCompleteProvider"/> that supports auto-completing string values in a property.
/// </summary>
public interface IValueAutoCompleteProvider : IAutoCompleteProvider
{
    /// <summary>
    /// Adds all auto-complete results for an <see cref="IValueSourceNode"/> being typed after a property.
    /// </summary>
    /// <param name="ctx">Workspace context.</param>
    /// <param name="results">List to add candidates to.</param>
    /// <param name="alreadyTypedPortion">Content to the left of the caret. May be empty if the value doesn't yet exist.</param>
    /// <param name="valueNode">The node being auto-completed. Could be an <see cref="IValueSourceNode"/> or <see cref="IPropertySourceNode"/> in rare cases.</param>
    /// <param name="parentNode">The parent node whose child is being auto-completed. This could be a <see cref="IPropertySourceNode"/> or <see cref="IListSourceNode"/>.</param>
    /// <param name="insertIndex">The index in the list where the new node would go, shifting any higher indices up by 1. If <paramref name="valueNode"/> is not <see langword="null"/>, this is the index of that node. If <paramref name="parentNode"/> is a property, this will be <c>0</c>.</param>
    /// <param name="keyContext">Context for the key-complete request.</param>
    void GetValueAutoCompleteCandidates(
        ref FileEvaluationContext ctx,
        IList<AutoCompleteResult> results,
        ReadOnlyMemory<char> alreadyTypedPortion,
        ISourceNode? valueNode,
        IParentSourceNode parentNode,
        int insertIndex,
        in AutoCompleteContext keyContext
    );
}

/// <summary>
/// An <see cref="IAutoCompleteProvider"/> that supports auto-completing string values in a list.
/// </summary>
public interface IListValueAutoCompleteProvider : IAutoCompleteProvider
{
    /// <summary>
    /// Adds all auto-complete results for an <see cref="IValueSourceNode"/> being typed into a list.
    /// </summary>
    /// <param name="ctx">Workspace context.</param>
    /// <param name="results">List to add candidates to.</param>
    /// <param name="alreadyTypedPortion">Content to the left of the caret. May be empty if the value doesn't yet exist.</param>
    /// <param name="listNode">The list that contains the value being auto-completed.</param>
    /// <param name="existingValueNode">If the value already exists, the node representing the existing value.</param>
    /// <param name="insertIndex">The index in the list where the new node would go, shifting any higher indices up by 1. If <paramref name="existingValueNode"/> is not <see langword="null"/>, this is the index of that node.</param>
    /// <param name="keyContext">Context for the key-complete request.</param>
    void GetListValueAutoCompleteCandidates(
        ref FileEvaluationContext ctx,
        IList<AutoCompleteResult> results,
        ReadOnlyMemory<char> alreadyTypedPortion,
        IListSourceNode listNode,
        IValueSourceNode? existingValueNode,
        int insertIndex,
        in AutoCompleteContext keyContext
    );
}

/// <summary>
/// An <see cref="IAutoCompleteProvider"/> that supports auto-completing keys and values in a dictionary.
/// </summary>
public interface IDictionaryAutoCompleteProvider : IAutoCompleteProvider
{
    /// <summary>
    /// Adds all auto-complete results for an <see cref="IPropertySourceNode"/> key being typed into a non-typed dictionary (ex. the <see cref="DictionaryType{TKeyType,TValueType}"/> class).
    /// </summary>
    /// <param name="ctx">Workspace context.</param>
    /// <param name="results">List to add candidates to.</param>
    /// <param name="alreadyTypedPortion">Content to the left of the caret. May be empty if the value doesn't yet exist.</param>
    /// <param name="dictionaryNode">The dictionary that contains the property being auto-completed.</param>
    /// <param name="existingPropertyNode">If the property already exists, the node representing the existing property.</param>
    /// <param name="insertIndex">The index in the list where the new node would go, shifting any higher indices up by 1. If <paramref name="existingPropertyNode"/> is not <see langword="null"/>, this is the index of that node.</param>
    /// <param name="keyContext">Context for the key-complete request.</param>
    void GetDictionaryKeyAutoCompleteCandidates(
        ref FileEvaluationContext ctx,
        IList<AutoCompleteResult> results,
        ReadOnlyMemory<char> alreadyTypedPortion,
        IDictionarySourceNode dictionaryNode,
        IPropertySourceNode? existingPropertyNode,
        int insertIndex,
        in AutoCompleteContext keyContext
    );

    /// <summary>
    /// Adds all auto-complete results for the value of an <see cref="IPropertySourceNode"/> key being typed into a non-typed dictionary (ex. the <see cref="DictionaryType{TKeyType,TValueType}"/> class).
    /// </summary>
    /// <param name="ctx">Workspace context.</param>
    /// <param name="results">List to add candidates to.</param>
    /// <param name="alreadyTypedPortion">Content to the left of the caret. May be empty if the value doesn't yet exist.</param>
    /// <param name="propertyNode">The property node being auto-completed.</param>
    /// <param name="keyContext">Context for the key-complete request.</param>
    void GetDictionaryValueAutoCompleteCandidates(
        ref FileEvaluationContext ctx,
        IList<AutoCompleteResult> results,
        ReadOnlyMemory<char> alreadyTypedPortion,
        IPropertySourceNode propertyNode,
        in AutoCompleteContext keyContext
    );
}

public struct AutoCompleteContext
{
    /// <summary>
    /// The key used to trigger, or <c>\0</c> if unknown.
    /// </summary>
    public char TriggerKey;

    /// <summary>
    /// The position of the first character after the caret.
    /// </summary>
    public FilePosition CaretPosition;

    /// <summary>
    /// The most relevant property for this completion operation.
    /// </summary>
    /// <remarks>For values, this is usually the property containing the value, or the property containing the list containing the value.</remarks>
    public Lazy<AutoCompletePropertyInfo> Property;
}

public struct AutoCompletePropertyInfo
{
    public DatProperty? Property;
    public IType Type;
}