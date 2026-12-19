using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.Localization;

namespace QuroErp.Web.Components.Screens;

/// <summary>
/// Base of the Quro inputs: label with a required mark, lock rules from <see cref="LockMode"/> and the field policy
/// (<see cref="Policy"/>), registration for the form's required check and a <c>data-testid</c>.
/// </summary>
public abstract class QuroInputBase<TValue> : ComponentBase, IQuroField, IDisposable
{
    [CascadingParameter]
    public QuroFormContext? Form { get; set; }

    /// <summary>The screen's field policies, cascaded by the screen type component.</summary>
    [CascadingParameter]
    public QuroFieldPolicy? Policies { get; set; }

    [Inject]
    private IStringLocalizer<SharedResource> Localizer { get; set; } = default!;

    /// <summary>Translated label (a resource value). Without it the label is the policy's label key (<see cref="Policy"/>).</summary>
    [Parameter]
    public string Label { get; set; } = "";

    /// <summary>
    /// The field key, which is the field's label resource key (field-policy.md "필드 키"). The policy hides the field, shows
    /// the required marker or locks it; with <see cref="Required"/> and <see cref="LockMode"/> the stricter one applies.
    /// </summary>
    [Parameter]
    public string? Policy { get; set; }

    [Parameter]
    public TValue? Value { get; set; }

    [Parameter]
    public EventCallback<TValue?> ValueChanged { get; set; }

    [Parameter]
    public bool Required { get; set; }

    [Parameter]
    public LockMode LockMode { get; set; }

    /// <summary>Hides the label visually (grid cells). Screen readers still get it.</summary>
    [Parameter]
    public bool HideLabel { get; set; }

    /// <summary>
    /// Written as <c>data-testid</c> on the input element; on the field element when the input is a Quro.UI control
    /// bound to <see cref="Field"/>.
    /// </summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>
    /// Column of the form's data set (an S form record property) to bind to instead of <see cref="Value"/>
    /// (qurogrid-integration.md 10). Without a data set form the input stays bound to <see cref="Value"/>.
    /// </summary>
    [Parameter]
    public string? Field { get; set; }

    /// <summary>
    /// Columns the field takes in the old 4-column layout: 1, 2 or 4, drawn as 3, 6 or 12 of the 12-column field grid
    /// (entry-frame.md 3). <see cref="GridSpan"/> and the screen definition's span win over it.
    /// </summary>
    [Parameter]
    public int Span { get; set; } = 1;

    /// <summary>
    /// Columns of 12 the field takes (entry-frame.md 3), for a field the screen definition does not place. Without it the field
    /// takes the definition's <c>FieldDef.GridSpan</c> of its <see cref="Field"/> (a 12-column definition), else <see cref="Span"/> × 3.
    /// </summary>
    [Parameter]
    public int? GridSpan { get; set; }

    /// <summary>
    /// Validation error of the field (validation.md), already translated. It wins over every other state: the box turns red
    /// with a 2px border and the reason shows on the help line under the field (ui-components.md 1).
    /// </summary>
    [Parameter]
    public string? Error { get; set; }

    /// <summary>Input guidance on the help line under the field, when there is no error. Already translated.</summary>
    [Parameter]
    public string? Help { get; set; }

    /// <summary>
    /// Attached buttons at the right end of the box (<see cref="QuroBoxButton"/>, ui-components.md 1.1), e.g. the address
    /// search of a text field.
    /// </summary>
    [Parameter]
    public RenderFragment? BoxButton { get; set; }

    protected string InputId { get; } = "q" + Guid.NewGuid().ToString("N")[..10];

    /// <summary>The label shown and used in messages: <see cref="Label"/>, or the policy's label key translated.</summary>
    public string ShownLabel =>
        !string.IsNullOrEmpty(Label) || Policy is null ? Label : Localizer[Policies?.LabelKeyOf(Policy) ?? Policy];

    string IQuroField.Label => ShownLabel;

    /// <summary>The policy hides the field (it may still be shown by "show all fields").</summary>
    public bool IsPolicyHidden => Policy is not null && Policies?.IsHidden(Policy) == true;

    /// <summary>The field is drawn: not hidden by the policy, or shown by "show all fields".</summary>
    protected bool Drawn => Policy is null || Policies?.Hides(Policy) != true;

    public bool IsLocked => Form is { ReadOnly: true } || (Policy is not null && Policies?.Locks(Policy) == true) || LockMode switch
    {
        LockMode.Always => true,
        LockMode.NewOnly or LockMode.AfterLoad => Form is { IsNew: false },
        _ => false,
    };

    public bool IsRequiredNow => !IsLocked && !IsPolicyHidden
        && (Required || LockMode == LockMode.NewOnly || (Policy is not null && Policies?.Requires(Policy) == true));

    bool IQuroField.IsExcluded => IsPolicyHidden;

    /// <summary>
    /// The error shown: <see cref="Error"/> from the screen, else the shared rule error of the bound column the frame keeps
    /// (validation.md 3: checked when the user leaves the field, red only, no message box).
    /// </summary>
    protected string? ShownError => !string.IsNullOrEmpty(Error) ? Error
        : Bound && Form!.ErrorOf(Field) is { } error ? CellRules.TextOf(error, Localizer)
        : null;

    /// <summary>The field has a validation error (<see cref="Error"/> or a rule error of its column).</summary>
    public bool HasError => !string.IsNullOrEmpty(ShownError);

    /// <summary>The tooltip of a field with an error: its reason (validation.md 1).</summary>
    protected string? ErrorTitle => HasError ? ShownError : null;

    /// <summary>
    /// The one state class of the field (ui-components.md 1): error &gt; required &gt; default; a locked field is read-only
    /// (it is never required). The AI state comes with the next version.
    /// </summary>
    protected string? StateClass => HasError ? "q-field--error"
        : IsLocked ? "q-field--readonly"
        : IsRequiredNow ? "q-field--required"
        : null;

    /// <summary>
    /// Field color by state (entry-frame.md 3, ui-components.md 1): required light yellow with "*" after the label, other
    /// input white, locked gray, error red. Required includes a field made required by its lock mode or the field policy.
    /// Screens never set colors. A hidden field shown by "show all fields" gets the policy marker. The quro-field-* classes
    /// stay for screens and tests that find fields by them; the colors come from the q-field classes.
    /// </summary>
    protected string FieldClass(string? extra = null) => string.Join(' ', new[]
    {
        "quro-field",
        "q-field",
        extra,
        IsLocked ? "quro-field-readonly" : "quro-field-input",
        IsRequiredNow ? "quro-field-required" : null,
        StateClass,
        IsPolicyHidden ? "quro-field-policy-hidden" : null,
        SpanClass,
    }.Where(c => c is not null));

    /// <summary>The field's place on the 12-column field grid: its own span, the definition's, or the 4-column span × 3.</summary>
    protected string? SpanClass => (GridSpan ?? Form?.Spans.SpanOf(Field)) is { } span ? FormSpans.ClassOf(span)
        : Span is 2 or 4 ? $"quro-span-{Span}"
        : null;

    /// <summary>Id of the help line, which the input names in <c>aria-describedby</c>.</summary>
    protected string HelpId => InputId + "-help";

    /// <summary>The help line shows: an error reason or input guidance.</summary>
    protected bool HasHelp => HasError || !string.IsNullOrEmpty(Help);

    /// <summary><c>aria-invalid</c> of the input: "true" with an error, else not written.</summary>
    protected string? AriaInvalid => HasError ? "true" : null;

    /// <summary><c>aria-describedby</c> of the input: the help line when it shows.</summary>
    protected string? DescribedBy => HasHelp ? HelpId : null;

    /// <summary>The field's label for its input; required fields get a "*" (screens.md "필수 입력").</summary>
    protected RenderFragment FieldLabel(bool required) => builder => BuildLabel(builder, required);

    /// <summary>
    /// The help line under the field (ui-components.md 1): the error reason (danger) or the guidance (ink-muted). Nothing
    /// without either. Its test id is the field's with <c>-help</c> (entry-frame.md 8).
    /// </summary>
    protected RenderFragment HelpLine() => builder =>
    {
        if (!HasHelp)
        {
            return;
        }
        builder.OpenElement(0, "p");
        builder.AddAttribute(1, "id", HelpId);
        builder.AddAttribute(2, "class", "q-field__help");
        builder.AddAttribute(3, "data-testid", TestId is null ? null : TestId + "-help");
        builder.AddContent(4, HasError ? ShownError : Help);
        builder.CloseElement();
    };

    private void BuildLabel(RenderTreeBuilder builder, bool required)
    {
        builder.OpenElement(0, "label");
        builder.AddAttribute(1, "for", InputId);
        builder.AddAttribute(2, "class", HideLabel ? "q-field__label quro-visually-hidden" : "q-field__label");
        builder.AddContent(3, ShownLabel);
        if (required)
        {
            builder.OpenElement(4, "span");
            builder.AddAttribute(5, "class", "quro-required q-field__req");
            builder.AddAttribute(6, "aria-hidden", "true");
            builder.AddContent(7, "*");
            builder.CloseElement();
        }
        if (IsPolicyHidden)
        {
            // Only "show all fields" draws a hidden field (BC-BR-435)
            builder.OpenElement(8, "span");
            builder.AddAttribute(9, "class", "quro-policy-hidden-mark");
            builder.AddContent(10, Localizer["Common.HiddenByPolicy"]);
            builder.CloseElement();
        }
        builder.CloseElement();
    }

    public abstract bool IsEmpty { get; }

    /// <summary>The input is bound to a column of the form's data set.</summary>
    protected bool Bound => Field is not null && Form?.Data is not null;

    /// <summary>The bound column's value, or <see cref="Value"/>.</summary>
    protected TValue? Current => Bound ? (TValue?)Form!.Data!.GetValue(Field!) : Value;

    string? IQuroField.Field => Bound ? Field : null;

    protected override void OnInitialized()
    {
        Form?.Register(this);
        if (Bound)
        {
            Form!.Changed += OnFormChanged;
        }
        if (Policies is not null)
        {
            Policies.Changed += OnPolicyChanged;
        }
    }

    // NewOnly fields are required only while the record is new, so the column follows the lock state
    protected override void OnParametersSet() => SyncColumn();

    private void OnFormChanged()
    {
        SyncColumn();
        _ = InvokeAsync(StateHasChanged);
    }

    private void OnPolicyChanged()
    {
        SyncColumn();
        _ = InvokeAsync(StateHasChanged);
    }

    // The bound column is required as the input shows it; a field the policy hides leaves Validate's required check
    private void SyncColumn()
    {
        if (Bound)
        {
            Form!.Data!.Require(Field!, IsRequiredNow, IsPolicyHidden);
        }
    }

    protected Task SetValueAsync(TValue? value)
    {
        if (Bound)
        {
            Form!.Data!.SetValue(Field!, value);
            return Task.CompletedTask;
        }
        return ValueChanged.InvokeAsync(value);
    }

    public void Dispose()
    {
        if (Form is not null)
        {
            Form.Changed -= OnFormChanged;
        }
        if (Policies is not null)
        {
            Policies.Changed -= OnPolicyChanged;
        }
        // A field the form no longer shows (e.g. the password of a loaded user) no longer makes its column required
        if (Bound)
        {
            Form!.Data!.Require(Field!, false);
        }
        Form?.Unregister(this);
        GC.SuppressFinalize(this);
    }
}
