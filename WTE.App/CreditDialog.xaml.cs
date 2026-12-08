using System.Windows;
using WTE.Core;

namespace WTE.App;

/// <summary>Asks who made a theme and where it is published.</summary>
public partial class CreditDialog : Window
{
    /// <summary>The credit entered; null after Remove.</summary>
    public Credit? Result { get; private set; }
    readonly string search;

    /// <param name="themeName">Used for the DeviantArt search.</param>
    public CreditDialog(string themeName, Credit? current, bool editing)
    {
        InitializeComponent();
        search = themeName;
        Heading.Text = $"Who made {themeName}?";
        AuthorBox.Text = current?.Author ?? "";
        UrlBox.Text = current?.Url ?? "";
        ProfileBox.Text = current?.AuthorUrl ?? "";
        RemoveButton.Visibility = editing && current is not null ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.Content = editing ? "Cancel" : "Skip";
        Loaded += (_, _) => (AuthorBox.Text.Length == 0 ? AuthorBox : UrlBox).Focus();
    }

    void Search_Click(object sender, RoutedEventArgs e)
    {
        var q = AuthorBox.Text.Trim().Length > 0 ? $"{search} {AuthorBox.Text.Trim()}" : search;
        ThemeActions.OpenUrl($"https://www.deviantart.com/search?q={Uri.EscapeDataString(q)}");
    }

    void Save_Click(object sender, RoutedEventArgs e)
    {
        var author = AuthorBox.Text.Trim();
        var url = UrlBox.Text.Trim();
        var profile = ProfileBox.Text.Trim();
        string? problem =
            author.Length == 0 ? "Enter the author's name." :
            url.Length > 0 && !Credit.IsWebLink(url) ? "The theme page must be a web address (https://…)." :
            profile.Length > 0 && !Credit.IsWebLink(profile) ? "The profile must be a web address (https://…)." : null;
        if (problem is not null)
        {
            Error.Text = problem;
            Error.Visibility = Visibility.Visible;
            return;
        }
        Result = new Credit(author, url.Length > 0 ? url : null, null, profile.Length > 0 ? profile : null);
        DialogResult = true;
    }

    void Remove_Click(object sender, RoutedEventArgs e)
    {
        Result = null;
        DialogResult = true;
    }
}
