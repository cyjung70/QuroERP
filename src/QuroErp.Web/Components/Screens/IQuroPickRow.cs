namespace QuroErp.Web.Components.Screens;

/// <summary>A source row of an MM screen in pick mode: the check of the source list's check column (screen-templates.md 4).</summary>
public interface IQuroPickRow
{
    bool Picked { get; set; }
}
