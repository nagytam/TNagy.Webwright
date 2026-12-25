namespace TNagy.Webwright;

/// <summary>An ARIA role, for <see cref="ILocator"/> and <see cref="IPage"/> <c>GetByRole</c>. Each member is the role's
/// lowercase name, so <c>AriaRole.Tab</c> means <c>"tab"</c>.</summary>
public enum AriaRole
{
    Alert, Alertdialog, Application, Article, Banner, Blockquote, Button, Caption, Cell, Checkbox, Code,
    Columnheader, Combobox, Complementary, Contentinfo, Definition, Deletion, Dialog, Directory, Document,
    Emphasis, Feed, Figure, Form, Generic, Grid, Gridcell, Group, Heading, Img, Insertion, Link, List, Listbox,
    Listitem, Log, Main, Marquee, Math, Menu, Menubar, Menuitem, Menuitemcheckbox, Menuitemradio, Meter,
    Navigation, None, Note, Option, Paragraph, Presentation, Progressbar, Radio, Radiogroup, Region, Row,
    Rowgroup, Rowheader, Scrollbar, Search, Searchbox, Separator, Slider, Spinbutton, Status, Strong,
    Subscript, Superscript, Switch, Tab, Table, Tablist, Tabpanel, Term, Textbox, Time, Timer, Toolbar,
    Tooltip, Tree, Treegrid, Treeitem,
}

internal static class AriaRoleNames
{
    /// <summary>The role name the browser matches, such as <c>tab</c>.</summary>
    internal static string ToRoleName(this AriaRole role) => role.ToString().ToLowerInvariant();
}
