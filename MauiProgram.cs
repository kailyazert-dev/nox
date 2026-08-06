using CommunityToolkit.Maui;
using Microsoft.Extensions.Logging;

namespace Nox;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		var builder = MauiApp.CreateBuilder();
		builder
			.UseMauiApp<App>()
			.UseMauiCommunityToolkit()
			.ConfigureFonts(fonts =>
			{
				fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
				fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
			});

		// Les bulles de message utilisent un Editor en lecture seule pour permettre la
		// sélection de texte à la souris. On retire son style natif de champ de saisie
		// (bordure/soulignement) pour qu'il ressemble à du simple texte, sans toucher aux
		// autres Editor éditables de l'appli (ex: le prompt système dans les paramètres).
#if WINDOWS
		Microsoft.Maui.Handlers.EditorHandler.Mapper.AppendToMapping("Nox.ReadOnlyEditorNoChrome", (handler, view) =>
		{
			if (!view.IsReadOnly)
				return;

			var textBox = handler.PlatformView;
			var transparent = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);

			void RemoveChrome()
			{
				textBox.BorderThickness = new Microsoft.UI.Xaml.Thickness(0);
				textBox.BorderBrush = transparent;
				textBox.Background = transparent;
			}

			// Le style WinUI natif dessine un soulignement d'accent séparé de BorderBrush,
			// visible seulement au focus/survol. On le neutralise en surchargeant les
			// ressources de style directement sur cette instance (n'affecte pas les autres
			// champs de saisie de l'appli, comme le prompt système dans les paramètres).
			foreach (var key in new[]
			{
				"TextControlBorderBrush",
				"TextControlBorderBrushPointerOver",
				"TextControlBorderBrushFocused",
				"TextControlBorderBrushDisabled",
				"TextControlBackground",
				"TextControlBackgroundPointerOver",
				"TextControlBackgroundFocused",
				"TextControlBackgroundDisabled",
			})
			{
				textBox.Resources[key] = transparent;
			}

			RemoveChrome();
			textBox.UseSystemFocusVisuals = false;
			textBox.GotFocus += (_, _) => RemoveChrome();
			textBox.LostFocus += (_, _) => RemoveChrome();
		});
#elif ANDROID
		Microsoft.Maui.Handlers.EditorHandler.Mapper.AppendToMapping("Nox.ReadOnlyEditorNoChrome", (handler, view) =>
		{
			if (view.IsReadOnly)
				handler.PlatformView.Background = null;
		});
#endif

#if DEBUG
		builder.Logging.AddDebug();
#endif

		return builder.Build();
	}
}
