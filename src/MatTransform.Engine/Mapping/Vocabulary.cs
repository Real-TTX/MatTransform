using System.Text.Json.Serialization;

namespace MatTransform.Engine.Mapping;

/// <summary>An entry of the dictionary that says which column belongs to which field. The entries are ordered and the upper one wins.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(SameNameEntry), "sameName")]
[JsonDerivedType(typeof(WordEntry), "word")]
public abstract record VocabularyEntry;

/// <summary>The column is called exactly like the field.</summary>
public sealed record SameNameEntry : VocabularyEntry;

/// <param name="Word">The name of the column. With a * all parts have to occur, in any order and each at the start of a word: <c>Art*Nr*</c>. With a * in front, <c>*preis</c>, the first one may stand anywhere.</param>
public sealed record WordEntry(string Word, string FieldId) : VocabularyEntry;
