namespace QuroErp.Web.Components.Screens;

/// <summary>
/// How a field locks (screens.md "잠김 필드", AS IS tag second digit).
/// </summary>
public enum LockMode
{
    None,

    /// <summary>Tag 3: required while new, locked once the record is loaded or saved (e.g. a key).</summary>
    NewOnly,

    /// <summary>Tag 4: always read-only.</summary>
    Always,

    /// <summary>Tag 5: editable while new, locked once the record is loaded or saved.</summary>
    AfterLoad,
}

/// <summary>Letter case applied to typed text (screens.md "대문자 변환", AS IS tag third digit).</summary>
public enum TextCase
{
    None,
    Upper,
    Lower,
}

/// <summary>A form input known to its form, for the client-side required check.</summary>
public interface IQuroField
{
    string Label { get; }

    /// <summary>The data set column the input is bound to, or null for an input bound with @bind-Value.</summary>
    string? Field => null;

    bool IsRequiredNow { get; }

    /// <summary>The field policy hides the input, so its column leaves the data set's required check (field-policy.md 3).</summary>
    bool IsExcluded => false;

    bool IsEmpty { get; }

    /// <summary>The input cannot be changed now, so its rules are not checked at save.</summary>
    bool IsLocked => false;
}

/// <summary>
/// State shared by a form and its inputs: whether the record is new (lock rules) and which inputs exist (required check).
/// </summary>
public sealed class QuroFormContext
{
    private readonly List<IQuroField> _fields = [];

    /// <summary>True until the record is loaded or saved.</summary>
    public bool IsNew { get; internal set; } = true;

    /// <summary>The user may only read (no Full Access, BC-BR-214): every input is locked.</summary>
    public bool ReadOnly { get; internal set; }

    /// <summary>Where the screen definition puts the fields on the 12-column field grid (entry-frame.md 3).</summary>
    public FormSpans Spans { get; set; } = FormSpans.None;

    /// <summary>The record as a one-row data set (S forms); inputs with a <c>Field</c> bind to it. Null in other forms.</summary>
    public QuroFormData? Data { get; internal set; }

    /// <summary>
    /// Raised when the record, its values or the lock state change. Bound inputs have no callback parameter, so the form
    /// drawing again does not draw them; they draw on this instead.
    /// </summary>
    public event Action? Changed;

    internal void NotifyChanged() => Changed?.Invoke();

    internal void Register(IQuroField field) => _fields.Add(field);

    internal void Unregister(IQuroField field) => _fields.Remove(field);

    /// <summary>The first required input that is empty, or null.</summary>
    public IQuroField? FirstMissing() => _fields.FirstOrDefault(f => f.IsRequiredNow && f.IsEmpty);

    /// <summary>
    /// Sets the required columns of the bound inputs as they are now. NewOnly inputs stop being required once the record is
    /// loaded, which does not always set their parameters again.
    /// </summary>
    internal void SyncRequired()
    {
        foreach (var field in _fields)
        {
            if (Data is not null && field.Field is { } column)
            {
                Data.Require(column, field.IsRequiredNow, field.IsExcluded);
            }
        }
    }

    /// <summary>The input bound to a data set column, for the label in a validation message.</summary>
    public IQuroField? Find(string field) =>
        _fields.FirstOrDefault(f => string.Equals(f.Field, field, StringComparison.OrdinalIgnoreCase));

    private readonly Dictionary<string, QuroErp.Validation.ValidationError> _errors = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The shared rules of the header fields (validation.md 3): a bound field is checked when the user leaves it and before save.
    /// Null checks nothing.
    /// </summary>
    public QuroErp.Validation.DocumentRules.DocumentRuleSet? Rules { get; internal set; }

    /// <summary>The rule error of a bound field (its column name), or null. The input draws it red with the reason.</summary>
    public QuroErp.Validation.ValidationError? ErrorOf(string? field) =>
        field is not null && _errors.TryGetValue(field, out var error) ? error : null;

    /// <summary>The bound inputs that have a rule error now, in the order they were drawn.</summary>
    public IReadOnlyList<string> ErrorFields =>
        [.. _fields.Select(f => f.Field).OfType<string>().Where(_errors.ContainsKey).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Header errors on fields no input is bound to (e.g. a 400 error on a field the screen draws itself).</summary>
    public int UnboundErrorCount => _errors.Keys.Count(k => Find(k) is null);

    /// <summary>
    /// Runs the rule of the bound column on its value and keeps the error, or clears it when the value fits. Returns true when the
    /// value fits.
    /// </summary>
    public bool CheckField(string field, object? value) => SetError(field, CellRules.CheckHeader(Rules, field, value));

    /// <summary>Sets or clears (null) the error of a bound column, e.g. one a 400 response named. Returns true when cleared.</summary>
    public bool SetError(string field, QuroErp.Validation.ValidationError? error)
    {
        if (error is null)
        {
            _errors.Remove(field);
            return true;
        }
        _errors[field] = error;
        return false;
    }

    /// <summary>
    /// Checks every bound input that is drawn and not locked, and returns the fields with an error after it (a 400 error stays
    /// until the field changes).
    /// </summary>
    internal IReadOnlyList<string> CheckAll()
    {
        if (Data is not null)
        {
            foreach (var field in _fields.Where(f => !f.IsLocked && !f.IsExcluded).Select(f => f.Field).OfType<string>())
            {
                if (CellRules.CheckHeader(Rules, field, Data.GetValue(field)) is { } error)
                {
                    _errors[field] = error;
                }
            }
        }
        return ErrorFields;
    }

    /// <summary>Forgets every field error, when a record is loaded or started.</summary>
    internal void ClearErrors() => _errors.Clear();
}
