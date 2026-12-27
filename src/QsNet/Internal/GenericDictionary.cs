#if NETSTANDARD2_0
using System;
using System.Collections.Generic;
#endif
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace QsNet.Internal;

/// <summary>
///     A dictionary that has only generic interfaces, such as <c>ExpandoObject</c> or <c>JsonObject</c>. The encoder
///     copies it into an ordinary dictionary and writes that.
/// </summary>
/// <remarks>
///     A type that is also a list stays one: it implements <see cref="IList" />, or a generic list of something other
///     than its own entries. So does one that also enumerates something else, unless its entries are pairs of a
///     string and an object, which are read by their own interface. A type is told apart by its metadata, found once,
///     so no code of the value runs.
/// </remarks>
internal sealed class GenericDictionary
{
    private static readonly ConditionalWeakTable<Type, GenericDictionary> Types = new();
    private static readonly GenericDictionary Other = new(false, false, null, null, null);

    private readonly bool _isDictionary;
    private readonly bool _stringKeys;

    // All null for entries of a string and an object, which are read without reflection.
    private readonly MethodInfo? _entries;
    private readonly PropertyInfo? _key;
    private readonly PropertyInfo? _value;

    private GenericDictionary(
        bool isDictionary,
        bool stringKeys,
        MethodInfo? entries,
        PropertyInfo? key,
        PropertyInfo? value
    )
    {
        _isDictionary = isDictionary;
        _stringKeys = stringKeys;
        _entries = entries;
        _key = key;
        _value = value;
    }

    /// <summary>
    ///     Returns how to copy <paramref name="value" />, or <see langword="null" /> when it is no such dictionary.
    /// </summary>
    public static GenericDictionary? Of(object? value)
    {
        // The commonest values need no look-up.
        if (value is null or string or Array)
            return null;

        var type = value.GetType();
        if (type == typeof(List<object?>) || type == typeof(List<string>) || type == typeof(List<int>))
            return null;

        return Of(type);
    }

    /// <summary>
    ///     Returns how to copy a value of <paramref name="type" />, or <see langword="null" /> when the type is no such
    ///     dictionary.
    /// </summary>
    public static GenericDictionary? Of(Type type)
    {
        var found = Types.GetValue(type, Classify);
        return found._isDictionary ? found : null;
    }

    /// <summary>
    ///     Copies a value into an ordinary dictionary, in its own enumeration order: one with string keys when its keys
    ///     are strings, otherwise one with object keys.
    /// </summary>
    public IDictionary Copy(object value)
    {
        if (_key is null)
        {
            var pairs = new Dictionary<string, object?>();
            foreach (var pair in (IEnumerable<KeyValuePair<string, object?>>)value)
                if (pair.Key is not null)
                    pairs[pair.Key] = pair.Value;
            return pairs;
        }

        IDictionary copy = _stringKeys
            ? new Dictionary<string, object?>()
            : new PreservedKeyDictionary();
        var entries = EnumeratorOf(value);
        using (entries as IDisposable)
            while (entries.MoveNext())
            {
                var entry = entries.Current;
                var key = _key.GetValue(entry);
                if (key is not null)
                    copy[key] = _value!.GetValue(entry);
            }

        return copy;
    }

    // The entries come from the generic interface, as the other enumerator of a type may give something else, such as
    // a DictionaryEntry or the values alone.
    private IEnumerator EnumeratorOf(object value)
    {
        try
        {
            return (IEnumerator)_entries!.Invoke(value, null)!;
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            throw;
        }
    }

    private static GenericDictionary Classify(Type type)
    {
        if (!typeof(IEnumerable).IsAssignableFrom(type) || typeof(IDictionary).IsAssignableFrom(type)
                                                        || typeof(IList).IsAssignableFrom(type))
            return Other;

        // With more than one dictionary interface, entries of a string and an object come first, then a mutable one.
        var interfaces = type.GetInterfaces();
        Type[]? chosen = null;
        var chosenRank = 0;
        foreach (var candidate in interfaces)
        {
            if (!candidate.IsGenericType)
                continue;

            var definition = candidate.GetGenericTypeDefinition();
            var mutable = definition == typeof(IDictionary<,>);
            if (!mutable && definition != typeof(IReadOnlyDictionary<,>))
                continue;

            var arguments = candidate.GetGenericArguments();
            var rank = arguments[0] == typeof(string) && arguments[1] == typeof(object) ? 3 : mutable ? 2 : 1;
            if (rank <= chosenRank)
                continue;

            chosen = arguments;
            chosenRank = rank;
        }

        if (chosen is null)
            return Other;

        Type? entryType = null;
        MethodInfo? entries = null;
        foreach (var candidate in interfaces)
        {
            if (!candidate.IsGenericType)
                continue;

            var definition = candidate.GetGenericTypeDefinition();
            var isList = definition == typeof(IList<>) || definition == typeof(IReadOnlyList<>);
            if (!isList && definition != typeof(IEnumerable<>))
                continue;

            var item = candidate.GetGenericArguments()[0];
            // A list of its own entries is the dictionary seen by position; any other list is a list. Entries of other
            // types are read by enumerating the value, which must then give nothing else.
            if (IsEntry(item, chosen))
            {
                entryType = item;
                if (!isList)
                    entries = candidate.GetMethod("GetEnumerator");
            }
            else if (isList || chosenRank < 3)
                return Other;
        }

        if (chosenRank == 3)
            return new GenericDictionary(true, true, null, null, null);

        var key = entryType?.GetProperty("Key");
        var value = entryType?.GetProperty("Value");
        return entries is null || key is null || value is null
            ? Other
            : new GenericDictionary(true, chosen[0] == typeof(string), entries, key, value);
    }

    private static bool IsEntry(Type item, Type[] arguments)
    {
        if (!item.IsGenericType || item.GetGenericTypeDefinition() != typeof(KeyValuePair<,>))
            return false;

        var parts = item.GetGenericArguments();
        return parts[0] == arguments[0] && parts[1] == arguments[1];
    }
}

/// <summary>
///     An <see cref="IDictionary" /> that preserves every distinct key instance and source enumeration order when
///     copying non-string-keyed dictionaries, even if distinct keys compare equal under their default
///     <see cref="object.Equals(object?)" /> implementation (for example, dictionaries backed by a reference-equality
///     comparer).
/// </summary>
internal sealed class PreservedKeyDictionary : IDictionary
{
    private sealed class ReferenceKeyComparer : IEqualityComparer<object>
    {
        public static readonly ReferenceKeyComparer Instance = new();

        public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);

        public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
    }

    private sealed class EntryEnumerator(List<DictionaryEntry> entries) : IDictionaryEnumerator
    {
        private int _index = -1;

        public DictionaryEntry Entry => entries[_index];

        public object Key => entries[_index].Key;

        public object? Value => entries[_index].Value;

        public object Current => Entry;

        public bool MoveNext()
        {
            if (_index + 1 >= entries.Count)
                return false;

            _index++;
            return true;
        }

        public void Reset() => _index = -1;
    }

    private readonly List<DictionaryEntry> _entries;
    private readonly Dictionary<object, int> _byRef;
    private Dictionary<object, object?>? _byVal;

    public PreservedKeyDictionary(int capacity = 0)
    {
        _entries = capacity > 0 ? new List<DictionaryEntry>(capacity) : [];
        _byRef = capacity > 0
            ? new Dictionary<object, int>(capacity, ReferenceKeyComparer.Instance)
            : new Dictionary<object, int>(ReferenceKeyComparer.Instance);
    }

    public int Count => _entries.Count;

    public bool IsFixedSize => false;

    public bool IsReadOnly => false;

    public bool IsSynchronized => false;

    public object SyncRoot => this;

    public ICollection Keys
    {
        get
        {
            var keys = new List<object>(_entries.Count);
            foreach (var entry in _entries)
                keys.Add(entry.Key);
            return keys;
        }
    }

    public ICollection Values
    {
        get
        {
            var values = new List<object?>(_entries.Count);
            foreach (var entry in _entries)
                values.Add(entry.Value);
            return values;
        }
    }

    public object? this[object key]
    {
        get
        {
            if (_byRef.TryGetValue(key, out var index))
                return _entries[index].Value;

            return ValueLookup().TryGetValue(key, out var value) ? value : null;
        }
        set
        {
            _byVal = null;
            if (_byRef.TryGetValue(key, out var index))
            {
                _entries[index] = new DictionaryEntry(key, value);
                return;
            }

            _byRef[key] = _entries.Count;
            _entries.Add(new DictionaryEntry(key, value));
        }
    }

    public void Add(object key, object? value) => this[key] = value;

    public void Clear()
    {
        _entries.Clear();
        _byRef.Clear();
        _byVal = null;
    }

    public bool Contains(object key) => _byRef.ContainsKey(key) || ValueLookup().ContainsKey(key);

    public void CopyTo(Array array, int index) => ((ICollection)_entries).CopyTo(array, index);

    public IDictionaryEnumerator GetEnumerator() => new EntryEnumerator(_entries);

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public void Remove(object key) => throw new NotSupportedException();

    private Dictionary<object, object?> ValueLookup()
    {
        if (_byVal is not null)
            return _byVal;

        var map = new Dictionary<object, object?>(_entries.Count);
        foreach (var entry in _entries)
            map[entry.Key] = entry.Value;
        _byVal = map;
        return map;
    }
}
