using System;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using YtMusic.App.Platform;
using YtMusic.Services.Beta;

namespace YtMusic.App.Views;

/// <summary>
/// Settings → Seu perfil: display name, a ready-made avatar or the initials, a color, and the badges the server signed.
/// No photo upload (nothing to moderate) and no email: only the name, the avatar and the badges are ever shown to others.
/// </summary>
public sealed partial class SettingsPage
{
	private TextBox? _profileName;

	private string _profileKind = "ini";

	private string? _profileIcon;

	private int _profileColor = 7;

	private bool _profileBusy;

	/// <summary>A photo chosen and shrunk but not saved yet.</summary>
	private byte[]? _pendingPhoto;

	private bool _photoOnlyHere;

	/// <summary>Shows the pending (or saved) photo on an avatar made with the initials.</summary>
	private Border PhotoAware(Border avatar, bool photo)
	{
		byte[]? data = photo ? _pendingPhoto ?? App.Profiles.OwnPhoto : null;
		if (data != null)
		{
			_ = ProfileUi.ShowPhotoAsync(avatar, Task.FromResult<byte[]?>(data));
		}
		return avatar;
	}

	private async Task PickPhotoAsync()
	{
		Windows.Storage.StorageFile? file = await PhotoTools.PickAsync();
		if (file == null)
		{
			return;
		}
		byte[] original;
		try
		{
			original = await System.IO.File.ReadAllBytesAsync(file.Path);
		}
		catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
		{
			ShowProfileMessage("Não consegui abrir essa imagem.", true);
			return;
		}
		if (original.Length > 30 * 1024 * 1024)
		{
			ShowProfileMessage("Essa imagem é grande demais (máximo 30 MB).", true);
			return;
		}
		byte[]? avatar = await PhotoTools.MakeAvatarAsync(original);
		if (avatar == null)
		{
			ShowProfileMessage("Não consegui usar essa imagem. Tente outra (JPG ou PNG).", true);
			return;
		}
		App.Profiles.KeepOriginal(original, System.IO.Path.GetExtension(file.Path));
		_pendingPhoto = avatar;
		_profileKind = "photo";
		_profileBusy = true;
		RenderProfile();
		_profileBusy = false;
		ShowProfileMessage("Foto pronta. Clique em Salvar perfil.", false);
	}

	private void ShowProfileMessage(string text, bool error)
	{
		if (_profileMessage != null)
		{
			_profileMessage.Text = text;
			_profileMessage.Foreground = (Brush)Application.Current.Resources[error ? "Brush.Rose" : "Brush.TextSecondary"];
			_profileMessage.Visibility = Visibility.Visible;
		}
	}

	private TextBlock? _profileMessage;

	private void BuildProfile()
	{
		RenderProfile();
		EventHandler onChanged = delegate
		{
			DispatcherQueue.TryEnqueue(RenderProfile);
		};
		App.Profiles.Changed += onChanged;
		Unloaded += delegate
		{
			App.Profiles.Changed -= onChanged;
		};
		if (App.Beta.Credentials != null)
		{
			_ = RefreshProfileAsync();
		}
	}

	private async Task RefreshProfileAsync()
	{
		try
		{
			await App.Profiles.RefreshAsync();
		}
		catch (ProfileException)
		{
			// offline: the saved card (if any) still shows until it expires
		}
	}

	private void RenderProfile()
	{
		ProfilePanel.Children.Clear();
		ProfileCard? card = App.Profiles.Current;
		if (card != null && !_profileBusy)
		{
			_profileKind = App.Profiles.PhotoOnlyHere ? "photo" : card.AvatarKind;
			_profileIcon = card.AvatarIcon;
			_profileColor = card.AvatarColor;
			_photoOnlyHere = App.Profiles.PhotoOnlyHere;
			_pendingPhoto = null;
		}

		StackPanel header = new StackPanel { Spacing = 3.0 };
		TextBlock title = ArtistPage.Label("Seu perfil", 18.0);
		title.FontWeight = FontWeights.SemiBold;
		header.Children.Add(title);
		header.Children.Add(Wrapped("Aparece para as pessoas na sala do Ouvir junto e na Comunidade beta. Só o nome, o avatar e os selos: nada de e-mail."));
		ProfilePanel.Children.Add(header);

		if (App.Beta.Credentials == null)
		{
			ProfilePanel.Children.Add(Wrapped("Ative um convite do beta para criar seu perfil."));
			return;
		}

		// preview: what the others see
		string typed = _profileName?.Text ?? card?.Name ?? "";
		StackPanel preview = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12.0 };
		preview.Children.Add(PhotoAware(ProfileUi.Avatar(_profileKind == "photo" ? "ini" : _profileKind, _profileIcon, _profileColor, string.IsNullOrWhiteSpace(typed) ? "?" : typed, 52.0), _profileKind == "photo"));
		StackPanel who = new StackPanel { Spacing = 4.0, VerticalAlignment = VerticalAlignment.Center };
		TextBlock shown = ArtistPage.Label(card?.Name ?? "Sem perfil ainda", 15.0);
		shown.FontWeight = FontWeights.SemiBold;
		who.Children.Add(shown);
		who.Children.Add(card != null ? ProfileUi.Badges(card) : Wrapped("Escolha um nome e um avatar e salve."));
		preview.Children.Add(who);
		ProfilePanel.Children.Add(preview);

		_profileName = new TextBox
		{
			Header = "Nome de exibição",
			PlaceholderText = "Como você quer aparecer",
			MaxLength = ProfileCard.NameLimit,
			Text = typed
		};
		ProfilePanel.Children.Add(_profileName);

		// avatar: the initials or one of the ready-made icons
		ProfilePanel.Children.Add(ArtistPage.Label("Avatar", 13.0, "Brush.TextSecondary"));
		VariableSizedWrapGrid avatars = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 48.0, ItemHeight = 48.0 };
		bool hasPhoto = _pendingPhoto != null || App.Profiles.OwnPhoto != null;
		Border photoTile = hasPhoto ? PhotoAware(ProfileUi.Avatar("ini", null, _profileColor, typed, 36.0), true) : ProfileUi.Avatar("icon", null, _profileColor, typed, 36.0);
		if (!hasPhoto)
		{
			photoTile.Child = new FontIcon { Glyph = "", FontSize = 16.0, Foreground = new SolidColorBrush(Colors.White) };
		}
		avatars.Children.Add(Choice(photoTile, _profileKind == "photo", hasPhoto ? "Sua foto" : "Escolher foto", hasPhoto ? delegate
		{
			_profileKind = "photo";
		} : null));
		avatars.Children.Add(Choice(ProfileUi.Avatar("ini", null, _profileColor, string.IsNullOrWhiteSpace(typed) ? "?" : typed, 36.0), _profileKind == "ini", "Iniciais", delegate
		{
			_profileKind = "ini";
			_profileIcon = null;
		}));
		foreach ((string Id, string Glyph, string Label) icon in ProfileCard.Icons)
		{
			string id = icon.Id;
			avatars.Children.Add(Choice(ProfileUi.Avatar("icon", id, _profileColor, typed, 36.0), _profileKind == "icon" && _profileIcon == id, icon.Label, delegate
			{
				_profileKind = "icon";
				_profileIcon = id;
			}));
		}
		ProfilePanel.Children.Add(avatars);

		// photo: chosen from the PC, cropped and shrunk here; it can stay only on this PC
		StackPanel photoRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12.0 };
		Button pick = ArtistPage.Button(hasPhoto ? "Trocar foto…" : "Escolher foto…", "Button.Glass");
		pick.Click += async delegate
		{
			await PickPhotoAsync();
		};
		photoRow.Children.Add(pick);
		CheckBox onlyHere = new CheckBox { Content = "Não enviar, só neste PC", IsChecked = _photoOnlyHere, VerticalAlignment = VerticalAlignment.Center };
		ToolTipService.SetToolTip(onlyHere, "A foto fica só aqui; os outros veem as iniciais na cor escolhida.");
		onlyHere.Click += delegate
		{
			_photoOnlyHere = onlyHere.IsChecked == true;
		};
		photoRow.Children.Add(onlyHere);
		photoRow.Visibility = _profileKind == "photo" || !hasPhoto ? Visibility.Visible : Visibility.Collapsed;
		ProfilePanel.Children.Add(photoRow);

		ProfilePanel.Children.Add(ArtistPage.Label("Cor", 13.0, "Brush.TextSecondary"));
		VariableSizedWrapGrid colors = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 40.0, ItemHeight = 40.0 };
		for (int i = 0; i < ProfileCard.Colors.Count; i++)
		{
			int index = i;
			Border swatch = new Border { Width = 26.0, Height = 26.0, CornerRadius = new CornerRadius(13.0), Background = new SolidColorBrush(ProfileUi.ColorOf(i)) };
			colors.Children.Add(Choice(swatch, _profileColor == i, "Cor " + (i + 1), delegate
			{
				_profileColor = index;
			}));
		}
		ProfilePanel.Children.Add(colors);

		Button save = ArtistPage.Button(card == null ? "Criar perfil" : "Salvar perfil", "Button.Accent");
		save.Click += async delegate
		{
			await ProfileAction(save, () => App.Profiles.SaveAsync(_profileName?.Text ?? "", _profileKind, _profileIcon, _profileColor, _profileKind == "photo" ? _pendingPhoto : null, _profileKind == "photo" && _photoOnlyHere), "Perfil salvo.");
		};
		StackPanel actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8.0 };
		actions.Children.Add(save);
		if (card != null)
		{
			Button delete = ArtistPage.Button("Apagar perfil", "Button.Glass");
			delete.Click += async delegate
			{
				ContentDialog dialog = new ContentDialog
				{
					XamlRoot = XamlRoot,
					RequestedTheme = ElementTheme.Dark,
					Title = "Apagar seu perfil?",
					Content = "Seu nome, avatar e foto são apagados do servidor, junto com a sua lista de amigos, os pedidos e o \"ouvindo agora\". Você pode criar outro perfil depois, mas vai precisar adicionar os amigos de novo.",
					PrimaryButtonText = "Apagar",
					CloseButtonText = "Cancelar",
					DefaultButton = ContentDialogButton.Close
				};
				if (await dialog.ShowAsync() == ContentDialogResult.Primary)
				{
					_profileName = null;
					await ProfileAction(delete, () => App.Profiles.DeleteAsync(), "Perfil apagado.");
				}
			};
			actions.Children.Add(delete);
		}
		ProfilePanel.Children.Add(actions);

		_profileMessage = Wrapped("");
		_profileMessage.Visibility = Visibility.Collapsed;
		ProfilePanel.Children.Add(_profileMessage);
	}

	/// <summary>A clickable option of the editor (avatar or color), with a ring when it is the chosen one.</summary>
	private Button Choice(UIElement content, bool selected, string label, Action? pick)
	{
		pick ??= () => _ = PickPhotoAsync();
		Button button = new Button
		{
			Content = content,
			Padding = new Thickness(3.0),
			CornerRadius = new CornerRadius(22.0),
			Background = new SolidColorBrush(Colors.Transparent),
			BorderThickness = new Thickness(2.0),
			BorderBrush = selected ? new SolidColorBrush(Colors.White) : new SolidColorBrush(Colors.Transparent),
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center
		};
		ToolTipService.SetToolTip(button, label);
		Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, label);
		button.Click += delegate
		{
			pick();
			_profileBusy = true; // keep the choices that are not saved yet
			RenderProfile();
			_profileBusy = false;
		};
		return button;
	}

	private async Task ProfileAction(Button button, Func<Task<ProfileCard?>> action, string done)
	{
		button.IsEnabled = false;
		string? error = null;
		try
		{
			await action();
		}
		catch (ProfileException ex)
		{
			error = ex.Message;
		}
		button.IsEnabled = true;
		_profileBusy = error != null;
		RenderProfile();
		_profileBusy = false;
		if (_profileMessage != null)
		{
			_profileMessage.Text = error ?? done;
			_profileMessage.Foreground = (Brush)Application.Current.Resources[error != null ? "Brush.Rose" : "Brush.TextSecondary"];
			_profileMessage.Visibility = Visibility.Visible;
		}
	}

	private static TextBlock Wrapped(string text)
	{
		TextBlock block = ArtistPage.Label(text, 13.0, "Brush.TextSecondary");
		block.TextWrapping = TextWrapping.Wrap;
		block.TextTrimming = TextTrimming.None;
		return block;
	}
}
