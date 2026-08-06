using System.Diagnostics;
using System.Text;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Nox.Views;

/// <summary>
/// Affiche du texte Markdown sous forme rendue (gras, italique, listes, titres,
/// liens cliquables, blocs de code, tableaux) au lieu de la syntaxe brute. Utilisé pour les
/// bulles de réponse du modèle. On construit un empilement de Label MAUI à partir
/// de l'arbre produit par Markdig, plutôt que d'utiliser un contrôle tiers.
/// </summary>
/// <remarks>
/// Un type de bloc absent du <c>switch</c> de <see cref="RenderBlock"/> n'est pas affiché <em>et ne
/// provoque aucune erreur</em> : il disparaît, tout simplement. C'est pourquoi le pipeline Markdig
/// n'active que les extensions dont le rendu est écrit ici.
/// </remarks>
public class MarkdownView : ContentView
{
    // Couleurs d'accent du rendu, en deux jeux. La bulle du modèle est transparente : ce rendu se
    // retrouve donc sur le fond de page, blanc en thème Clair et presque noir en Sombre. Une teinte
    // unique ne peut pas convenir aux deux — les valeurs claires ci-dessous étaient invisibles sur
    // fond blanc (#22FFFFFF, du blanc à 13 %, en particulier).
    //
    // Aucun abonnement au changement de thème n'est nécessaire : TextColor est fourni par un
    // AppThemeBinding depuis le XAML, il change donc avec le thème, ce qui déclenche déjà
    // ScheduleRebuild — et Rebuild relit le thème courant.
    static readonly Color CodeColorLight = Color.FromArgb("#A85A00");   // code inline (ambre sombre)
    static readonly Color CodeColorDark = Color.FromArgb("#FFD479");    // code inline (ambre clair)
    static readonly Color LinkColorLight = Color.FromArgb("#0B5FBF");   // liens (bleu soutenu)
    static readonly Color LinkColorDark = Color.FromArgb("#6FB1FF");    // liens (bleu clair)
    static readonly Color CodeBlockBackgroundLight = Color.FromArgb("#14000000");
    static readonly Color CodeBlockBackgroundDark = Color.FromArgb("#22FFFFFF");

    static bool IsDarkTheme => Application.Current?.RequestedTheme == AppTheme.Dark;
    static Color CodeColor => IsDarkTheme ? CodeColorDark : CodeColorLight;
    static Color LinkColor => IsDarkTheme ? LinkColorDark : LinkColorLight;
    static Color CodeBlockBackground => IsDarkTheme ? CodeBlockBackgroundDark : CodeBlockBackgroundLight;

    const double BaseFontSize = 15;

    // Un peu plus petit que le texte courant : un tableau fait tenir plusieurs colonnes côte à côte
    // dans la largeur d'un paragraphe. Rien n'empêche de le remettre à BaseFontSize si le rendu
    // paraît trop petit — c'est un réglage de confort, pas une contrainte de mise en page.
    const double TableFontSize = 13;

    // Markdig n'analyse PAS les tableaux avec ses réglages par défaut : ils ne font pas partie de
    // CommonMark, c'est une extension. Sans ce pipeline, les lignes « | a | b | » sont vues comme un
    // paragraphe ordinaire et s'affichent en syntaxe brute.
    //
    // On active volontairement cette seule extension, et non UseAdvancedExtensions() : chaque
    // extension introduit des types de blocs que RenderBlock ne sait pas afficher, et un bloc non
    // géré y est silencieusement ignoré — donc invisible à l'écran, sans erreur pour le signaler.
    static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .Build();

    public static readonly BindableProperty MarkdownTextProperty = BindableProperty.Create(
        nameof(MarkdownText), typeof(string), typeof(MarkdownView), default(string), propertyChanged: OnInputChanged);

    public string? MarkdownText
    {
        get => (string?)GetValue(MarkdownTextProperty);
        set => SetValue(MarkdownTextProperty, value);
    }

    public static readonly BindableProperty TextColorProperty = BindableProperty.Create(
        nameof(TextColor), typeof(Color), typeof(MarkdownView), Colors.White, propertyChanged: OnInputChanged);

    public Color TextColor
    {
        get => (Color)GetValue(TextColorProperty);
        set => SetValue(TextColorProperty, value);
    }

    static void OnInputChanged(BindableObject bindable, object oldValue, object newValue) =>
        ((MarkdownView)bindable).ScheduleRebuild();

    // --- Limitation de cadence (streaming) ---
    //
    // Rebuild() ré-analyse tout le texte avec Markdig ET reconstruit tout l'arbre de Label.
    // Pendant un streaming, MarkdownText change ~40 fois par seconde : sans garde-fou, l'interface
    // se figerait sur une réponse longue. On plafonne donc à un rendu toutes les 100 ms.

    const int MinRebuildIntervalMs = 100;

    // Non démarré au départ : c'est ce qui distingue le tout premier rendu (immédiat) des suivants.
    readonly Stopwatch sinceLastRebuild = new();
    bool rebuildPending;

    void ScheduleRebuild()
    {
        // Un rendu est déjà programmé : inutile d'en ajouter un, il relira la dernière valeur
        // de MarkdownText au moment de s'exécuter. C'est ce qui garantit que le texte final
        // est toujours rendu, même si le flux s'arrête entre deux battements.
        if (rebuildPending)
            return;

        // Premier rendu : immédiat. Sinon chaque message afficherait une bulle vide pendant
        // 100 ms à l'ouverture d'une conversation, ce qui serait pire que le problème résolu.
        if (!sinceLastRebuild.IsRunning)
        {
            Rebuild();
            return;
        }

        var remaining = MinRebuildIntervalMs - (int)sinceLastRebuild.ElapsedMilliseconds;
        if (remaining <= 0)
        {
            Rebuild();
            return;
        }

        rebuildPending = true;
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(remaining), () =>
        {
            rebuildPending = false;
            Rebuild();
        });
    }

    void Rebuild()
    {
        sinceLastRebuild.Restart();
        var text = MarkdownText;
        if (string.IsNullOrWhiteSpace(text))
        {
            Content = null;
            return;
        }

        var container = new VerticalStackLayout { Spacing = 6 };
        var document = Markdown.Parse(text, Pipeline);
        RenderBlocks(container, document);
        Content = container;
    }

    // --- Rendu des blocs (paragraphes, titres, listes, code...) ---

    void RenderBlocks(Layout target, IEnumerable<Block> blocks)
    {
        foreach (var block in blocks)
            RenderBlock(target, block);
    }

    void RenderBlock(Layout target, Block block)
    {
        switch (block)
        {
            case HeadingBlock heading:
                target.Children.Add(new Label
                {
                    FormattedText = BuildFormatted(heading.Inline, new InlineStyle { Bold = true }),
                    FontSize = HeadingFontSize(heading.Level),
                    FontAttributes = FontAttributes.Bold,
                });
                break;

            case ParagraphBlock paragraph:
                target.Children.Add(new Label
                {
                    FormattedText = BuildFormatted(paragraph.Inline, new InlineStyle()),
                });
                break;

            case ListBlock list:
                RenderList(target, list);
                break;

            case QuoteBlock quote:
                // Citation : léger décalage à gauche pour la distinguer visuellement.
                var quoteContainer = new VerticalStackLayout { Spacing = 4, Margin = new Thickness(12, 0, 0, 0) };
                RenderBlocks(quoteContainer, quote);
                target.Children.Add(quoteContainer);
                break;

            case FencedCodeBlock fenced:
                target.Children.Add(BuildCodeBlock(GetLeafText(fenced)));
                break;

            case CodeBlock code:
                target.Children.Add(BuildCodeBlock(GetLeafText(code)));
                break;

            case Table table:
                target.Children.Add(BuildTable(table));
                break;

            case ThematicBreakBlock:
                target.Children.Add(new BoxView
                {
                    HeightRequest = 1,
                    Color = TextColor.WithAlpha(0.3f),
                    Margin = new Thickness(0, 4),
                });
                break;
        }
    }

    void RenderList(Layout target, ListBlock list)
    {
        var number = ParseStart(list.OrderedStart);
        foreach (var item in list.OfType<ListItemBlock>())
        {
            var marker = list.IsOrdered ? $"{number}." : "•";
            number++;

            var content = new VerticalStackLayout { Spacing = 4 };
            RenderBlocks(content, item);

            // Grille "puce | contenu" pour que le texte long reste aligné sous lui-même.
            var row = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition { Width = new GridLength(24) },
                    new ColumnDefinition { Width = GridLength.Star },
                },
                Margin = new Thickness(8, 0, 0, 0),
            };
            var markerLabel = new Label { Text = marker, TextColor = TextColor, FontSize = BaseFontSize };
            row.Add(markerLabel, 0, 0);
            row.Add(content, 1, 0);
            target.Children.Add(row);
        }
    }

    // --- Rendu des tableaux ---
    //
    // Toutes les colonnes sont en largeur « * », donc partagées à égalité : le tableau tient dans la
    // largeur de la bulle et ce sont les cellules qui reviennent à la ligne plutôt que de déborder.
    // Les alignements déclarés dans le Markdown (|:---|---:|) sont ignorés.
    Grid BuildTable(Table table)
    {
        var rows = table.OfType<TableRow>().ToList();
        var columnCount = rows.Count == 0 ? 1 : rows.Max(row => row.Count);

        var grid = new Grid
        {
            ColumnSpacing = 8,
            RowSpacing = 4,
            Margin = new Thickness(0, 2),
        };
        for (var i = 0; i < columnCount; i++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Star });

        // Les filets occupent leurs propres lignes de grille : l'indice de ligne avance donc plus
        // vite que l'indice de rangée du tableau, d'où ce compteur distinct.
        var gridRow = 0;

        for (var r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            for (var c = 0; c < row.Count; c++)
            {
                if (row[c] is TableCell cell)
                    grid.Add(BuildTableCell(cell, row.IsHeader), c, gridRow);
            }
            gridRow++;

            if (r == rows.Count - 1)
                continue;

            // Un filet entre chaque rangée, pas seulement sous l'en-tête : avec des colonnes
            // étroites, les cellules passent sur plusieurs lignes et l'on ne distingue plus où une
            // rangée s'arrête. Celui de l'en-tête est plus marqué.
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var separator = new BoxView
            {
                HeightRequest = 1,
                Color = TextColor.WithAlpha(row.IsHeader ? 0.35f : 0.12f),
            };
            grid.Add(separator, 0, gridRow);
            Grid.SetColumnSpan(separator, columnCount);
            gridRow++;
        }

        return grid;
    }

    // Une cellule contient des blocs, pas du texte : presque toujours un unique paragraphe, que l'on
    // rend alors en un seul Label (le cas courant, et le moins coûteux). Pour tout le reste — cellule
    // vide, liste, plusieurs paragraphes — on retombe sur le rendu de blocs habituel.
    View BuildTableCell(TableCell cell, bool isHeader)
    {
        if (cell.Count == 1 && cell[0] is ParagraphBlock paragraph)
        {
            return new Label
            {
                FormattedText = BuildFormatted(paragraph.Inline, new InlineStyle
                {
                    Bold = isHeader,
                    FontSize = TableFontSize,
                }),
                VerticalOptions = LayoutOptions.Start,
            };
        }

        var stack = new VerticalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Start };
        RenderBlocks(stack, cell);
        return stack;
    }

    Border BuildCodeBlock(string codeText) => new()
    {
        BackgroundColor = CodeBlockBackground,
        Padding = new Thickness(10, 8),
        StrokeThickness = 0,
        StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 },
        Content = new Label
        {
            Text = codeText,
            TextColor = TextColor,
            FontSize = BaseFontSize - 1,
        },
    };

    // --- Rendu des fragments en ligne (gras, italique, code, liens...) ---

    FormattedString BuildFormatted(ContainerInline? inlines, InlineStyle style)
    {
        var formatted = new FormattedString();
        if (inlines is not null)
            AppendInlines(formatted, inlines, style);
        return formatted;
    }

    void AppendInlines(FormattedString formatted, ContainerInline container, InlineStyle style)
    {
        foreach (var inline in container)
            AppendInline(formatted, inline, style);
    }

    void AppendInline(FormattedString formatted, Inline inline, InlineStyle style)
    {
        switch (inline)
        {
            case LiteralInline literal:
                formatted.Spans.Add(MakeSpan(literal.Content.ToString(), style));
                break;

            case EmphasisInline emphasis:
                var emphasized = style;
                // 1 délimiteur = italique, 2 = gras, 3 = les deux.
                if (emphasis.DelimiterCount >= 2) emphasized.Bold = true;
                if (emphasis.DelimiterCount % 2 == 1) emphasized.Italic = true;
                AppendInlines(formatted, emphasis, emphasized);
                break;

            case CodeInline codeInline:
                var codeStyle = style;
                codeStyle.Code = true;
                formatted.Spans.Add(MakeSpan(codeInline.Content, codeStyle));
                break;

            case LinkInline link:
                var linkStyle = style;
                linkStyle.LinkUrl = link.Url;
                AppendInlines(formatted, link, linkStyle);
                break;

            case AutolinkInline autolink:
                var autoStyle = style;
                autoStyle.LinkUrl = autolink.Url;
                formatted.Spans.Add(MakeSpan(autolink.Url, autoStyle));
                break;

            case LineBreakInline:
                formatted.Spans.Add(new Span { Text = " " });
                break;

            default:
                // Tout autre conteneur (ex: balise inconnue) : on descend dans ses enfants.
                if (inline is ContainerInline nested)
                    AppendInlines(formatted, nested, style);
                break;
        }
    }

    Span MakeSpan(string text, InlineStyle style)
    {
        var span = new Span
        {
            Text = text,
            FontSize = style.FontSize ?? BaseFontSize,
            TextColor = style.Code ? CodeColor : (style.LinkUrl is not null ? LinkColor : TextColor),
        };

        if (style.Bold && style.Italic) span.FontAttributes = FontAttributes.Bold | FontAttributes.Italic;
        else if (style.Bold) span.FontAttributes = FontAttributes.Bold;
        else if (style.Italic) span.FontAttributes = FontAttributes.Italic;

        if (style.LinkUrl is { } url && !string.IsNullOrWhiteSpace(url))
        {
            span.TextDecorations = TextDecorations.Underline;
            var tap = new TapGestureRecognizer();
            tap.Tapped += async (_, _) =>
            {
                try { await Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(url); }
                catch { /* URL invalide ou pas d'app pour l'ouvrir : on ignore silencieusement. */ }
            };
            span.GestureRecognizers.Add(tap);
        }

        return span;
    }

    // --- Utilitaires ---

    static double HeadingFontSize(int level) => level switch
    {
        1 => 22,
        2 => 20,
        3 => 18,
        4 => 16,
        _ => BaseFontSize,
    };

    static int ParseStart(string? orderedStart) =>
        int.TryParse(orderedStart, out var n) ? n : 1;

    static string GetLeafText(LeafBlock leaf)
    {
        var lines = leaf.Lines.Lines;
        var count = leaf.Lines.Count;
        var builder = new StringBuilder();
        for (var i = 0; i < count; i++)
        {
            builder.Append(lines[i].Slice.ToString());
            if (i < count - 1)
                builder.Append('\n');
        }
        return builder.ToString();
    }

    // Style courant transmis récursivement lors du parcours des fragments en ligne.
    struct InlineStyle
    {
        public bool Bold;
        public bool Italic;
        public bool Code;
        public string? LinkUrl;

        // Null = taille du texte courant. Sert aux cellules de tableau, plus petites. Doit être porté
        // par le Span : un Span ignore le FontSize du Label qui le contient.
        public double? FontSize;
    }
}
