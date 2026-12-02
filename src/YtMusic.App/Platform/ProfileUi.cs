using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;
using YtMusic.Services.Beta;

namespace YtMusic.App.Platform;

/// <summary>
/// How a beta profile looks everywhere (Settings, listening room, community): the avatar and the badges. Only a
/// <see cref="ProfileCard"/> that passed the signature check gets here with badges; without one there is a gray
/// avatar with the initials and no badge at all.
/// </summary>
internal static class ProfileUi
{
	internal static Color ColorOf(int index)
	{
		uint rgb = ProfileCard.Colors[Math.Clamp(index, 0, ProfileCard.Colors.Count - 1)];
		return Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
	}

	/// <summary>A round avatar: the chosen icon or the initials on the chosen color.</summary>
	internal static Border Avatar(string kind, string? icon, int color, string name, double size)
	{
		string? glyph = null;
		if (kind == "icon")
		{
			foreach ((string Id, string Glyph, string Label) i in ProfileCard.Icons)
			{
				if (i.Id == icon)
				{
					glyph = i.Glyph;
				}
			}
		}
		TextBlock text = new TextBlock
		{
			Text = glyph ?? ProfileCard.InitialsOf(name),
			FontFamily = glyph != null ? new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets") : FontFamily.XamlAutoFontFamily,
			FontSize = glyph != null ? size * 0.46 : size * 0.38,
			FontWeight = FontWeights.SemiBold,
			Foreground = new SolidColorBrush(Colors.White),
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center
		};
		return new Border
		{
			Width = size,
			Height = size,
			CornerRadius = new CornerRadius(size / 2.0),
			Background = new SolidColorBrush(ColorOf(color)),
			Child = text
		};
	}

	internal static Border Avatar(ProfileCard? card, string fallbackName, double size)
	{
		if (card != null)
		{
			Border avatar = Avatar(card.AvatarKind == "photo" ? "ini" : card.AvatarKind, card.AvatarIcon, card.AvatarColor, card.Name, size);
			// a photo: the initials show until it loads (from the cache, or the server, checked against the card's hash)
			ProfileService profiles = App.Profiles;
			bool mine = profiles.PhotoOnlyHere && card.Pid == profiles.Current?.Pid;
			if (card.AvatarKind == "photo" || mine)
			{
				_ = ShowPhotoAsync(avatar, profiles.PhotoAsync(card));
			}
			return avatar;
		}
		Border plain = Avatar("ini", null, 0, string.IsNullOrWhiteSpace(fallbackName) ? "?" : fallbackName, size);
		plain.Background = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
		return plain;
	}

	/// <summary>Friends are off since the launch (no panel, no "Adicionar amigo"); the code stays for later.</summary>
	internal const bool FriendsEnabled = false;

	/// <summary>
	/// Right-click menu "Adicionar amigo" for someone's signed profile (not shown for this PC's own). Sets a tooltip too.
	/// </summary>
	internal static void OfferFriend(FrameworkElement target, ProfileCard? card)
	{
		if (!FriendsEnabled || card == null || card.Pid == App.Profiles.Current?.Pid || App.Friends.Last?.Friends.Any(f => f.Pid == card.Pid) == true)
		{
			return;
		}
		MenuFlyout menu = new MenuFlyout();
		MenuFlyoutItem add = new MenuFlyoutItem { Text = "Adicionar " + card.Name + " como amigo", Icon = new FontIcon { Glyph = "" } };
		add.Click += async delegate
		{
			try
			{
				await YtMusic.App.Controls.FriendsPanel.AddFriendAsync(card.Pid);
			}
			catch (FriendsException)
			{
			}
		};
		menu.Items.Add(add);
		target.ContextFlyout = menu;
		ToolTipService.SetToolTip(target, "Clique com o botão direito para adicionar como amigo");
	}

	/// <summary>Puts a photo on an avatar (made by <see cref="Avatar(string, string?, int, string, double)"/>).</summary>
	internal static async Task ShowPhotoAsync(Border avatar, Task<byte[]?> photo)
	{
		byte[]? data = await photo;
		ImageBrush? brush = data == null ? null : await PhotoTools.BrushAsync(data);
		if (brush != null)
		{
			avatar.Background = brush;
			avatar.Child = null;
		}
	}

	internal static Border Pill(string text, Color background, Color foreground, UIElement? icon = null)
	{
		StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4.0, VerticalAlignment = VerticalAlignment.Center };
		if (icon != null)
		{
			row.Children.Add(icon);
		}
		row.Children.Add(new TextBlock { Text = text, FontSize = 10.0, FontWeight = FontWeights.SemiBold, CharacterSpacing = 80, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(foreground) });
		// a fixed height and a radius of exactly half of it: a larger radius is drawn as an oval by WinUI
		return new Border
		{
			Height = 18.0,
			CornerRadius = new CornerRadius(9.0),
			Padding = new Thickness(icon != null ? 5.0 : 9.0, 0.0, 9.0, 0.0),
			VerticalAlignment = VerticalAlignment.Center,
			Background = new SolidColorBrush(background),
			Child = row
		};
	}

	/// <summary>The Creator badge: the Audial icon and "CRIADOR".</summary>
	/// <summary>One small decoded logo for every Creator pill: a new one per pill blinked while it loaded.</summary>
	private static BitmapImage? _creatorLogo;

	internal static Border CreatorPill() => Pill("CRIADOR", Color.FromArgb(0x38, 0xF4, 0x3F, 0x5E), Color.FromArgb(255, 0xFE, 0xCD, 0xD3), new Image
	{
		Source = _creatorLogo ??= new BitmapImage(new Uri("ms-appx:///Assets/Logo.png")) { DecodePixelWidth = 24 },
		Width = 12.0,
		Height = 12.0,
		VerticalAlignment = VerticalAlignment.Center
	});

	internal static Border SupporterPill() => Pill("APOIADOR", Color.FromArgb(0x33, 0x8B, 0x5C, 0xF6), Color.FromArgb(255, 0xC4, 0xB5, 0xFD));

	internal static Border BetaPill() => Pill("BETA", Color.FromArgb(0x2A, 0xFB, 0x71, 0x85), Color.FromArgb(255, 0xFD, 0xA4, 0xAF));

	/// <summary>The badges of a signed card, Creator first. Nothing for a card that is missing (or failed the check).</summary>
	internal static StackPanel Badges(ProfileCard? card)
	{
		StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6.0, VerticalAlignment = VerticalAlignment.Center };
		if (card == null)
		{
			return row;
		}
		if (card.IsCreator)
		{
			row.Children.Add(CreatorPill());
		}
		if (card.IsSupporter)
		{
			row.Children.Add(SupporterPill());
		}
		if (card.IsBeta)
		{
			row.Children.Add(BetaPill());
		}
		return row;
	}
}
