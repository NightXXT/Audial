#!/usr/bin/env bash
# Monta o AppImage do Audial para Linux (x86_64).
#
#   ./build-appimage.sh                 publica o app, monta a pasta e (no Linux) gera o .AppImage
#   ./build-appimage.sh --skip-publish  reaproveita a pasta já publicada (ex.: publicada no Windows, empacotada no WSL)
#
# Resultado: src/YtMusic.Linux/bin/appimage/Audial-<versão>-x86_64.AppImage
# No Windows (Git Bash) só monta a pasta AppDir; o passo final (appimagetool/squashfs) precisa de Linux ou WSL.
# O VLC (só a parte de áudio) vai embutido; gere num Ubuntu 22.04 para o AppImage rodar nas distros de 2022 para cá.
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT="$(dirname "$HERE")"
OUT="$PROJECT/bin/appimage"
APPDIR="$OUT/AppDir"
VERSION="$(sed -n 's:.*<ApplicationDisplayVersion>\(.*\)</ApplicationDisplayVersion>.*:\1:p' "$PROJECT/YtMusic.Linux.csproj" | head -1)"
LOGO="$PROJECT/../YtMusic.App/Assets/Logo.png"
APPIMAGETOOL_VERSION="1.9.1"

# o SDK .NET 10 do Windows fica em %LOCALAPPDATA% (o "dotnet" do PATH lá é o 8)
# (com --skip-publish o .NET nem é usado: dá para empacotar numa máquina/VM sem o SDK)
if [ "${1:-}" = "--skip-publish" ] || [ -n "${DOTNET:-}" ]; then :
elif [ -n "${LOCALAPPDATA:-}" ] && [ -x "$(cygpath -u "$LOCALAPPDATA" 2>/dev/null)/Microsoft/dotnet10/dotnet.exe" ]; then DOTNET="$(cygpath -u "$LOCALAPPDATA")/Microsoft/dotnet10/dotnet.exe"
elif command -v dotnet >/dev/null 2>&1; then DOTNET=dotnet
else echo "Não achei o dotnet (SDK .NET 10). Defina DOTNET=/caminho/do/dotnet." >&2; exit 1
fi

echo "Audial $VERSION → $OUT"
if [ "${1:-}" != "--skip-publish" ]; then
	rm -rf "$APPDIR"
	mkdir -p "$APPDIR/usr/lib/audial"
	(cd "$PROJECT" && "$DOTNET" publish -f net10.0-desktop -c Release -r linux-x64 --self-contained -o "$APPDIR/usr/lib/audial" -nologo)
fi
[ -f "$APPDIR/usr/lib/audial/audial" ] || { echo "Falta a pasta publicada em $APPDIR/usr/lib/audial" >&2; exit 1; }

# atalho, ícone e descrição (nos lugares que o appimagetool e as lojas procuram)
mkdir -p "$APPDIR/usr/share/applications" "$APPDIR/usr/share/icons/hicolor/512x512/apps" "$APPDIR/usr/share/metainfo"
cp "$HERE/AppRun" "$APPDIR/AppRun"
cp "$HERE/br.com.audial.desktop" "$APPDIR/br.com.audial.desktop"
cp "$HERE/br.com.audial.desktop" "$APPDIR/usr/share/applications/"
cp "$LOGO" "$APPDIR/br.com.audial.png"
cp "$LOGO" "$APPDIR/usr/share/icons/hicolor/512x512/apps/br.com.audial.png"
cp "$HERE/br.com.audial.appdata.xml" "$APPDIR/usr/share/metainfo/"
# o Windows grava com fim de linha CRLF se o git converter: o AppRun precisa de LF
sed -i 's/\r$//' "$APPDIR/AppRun" "$APPDIR/br.com.audial.desktop" "$APPDIR/usr/share/applications/br.com.audial.desktop"
chmod +x "$APPDIR/AppRun" "$APPDIR/usr/lib/audial/audial"
ln -sf br.com.audial.png "$APPDIR/.DirIcon" 2>/dev/null || cp "$APPDIR/br.com.audial.png" "$APPDIR/.DirIcon"

if [ "$(uname -s)" != "Linux" ]; then
	echo
	echo "Pasta pronta: $APPDIR"
	echo "Para gerar o .AppImage, no Linux/WSL rode:  ./build-appimage.sh --skip-publish"
	exit 0
fi

# ---------- VLC embutido (só a parte de áudio) ----------
# Copia a libvlc desta máquina, os plugins que o Audial usa e as bibliotecas de que eles dependem para
# usr/lib/vlc. Assim o AppImage toca sem VLC instalado (Steam Deck, Silverblue, quem não quer instalar nada).
# A glibc desta máquina vira o mínimo exigido: gere num Ubuntu 22.04 (glibc 2.35) para rodar no Mint 21,
# Debian 12, Fedora 36+ e mais novos. Sem VLC aqui: sudo apt install vlc
#   AUDIAL_NO_BUNDLED_VLC=1 ./build-appimage.sh   → não embute (o AppImage usa o VLC do sistema)

# o que não se leva junto: a base do sistema (glibc, gcc), som/vídeo/janela da área de trabalho e o que toda distro tem
bundle_skip() {
	case "$1" in
		ld-linux*|libc.so*|libm.so*|libdl.so*|libpthread.so*|librt.so*|libresolv.so*|libutil.so*|libanl.so*|libnsl.so*) return 0 ;;
		libgcc_s.so*|libstdc++.so*) return 0 ;;
		libasound.so*|libpulse*.so*|libpipewire*.so*|libjack*.so*) return 0 ;;
		libX*.so*|libxcb*.so*|libGL*.so*|libEGL.so*|libdrm.so*|libgbm.so*|libwayland*.so*|libvulkan.so*) return 0 ;;
		libdbus-1.so*|libsystemd.so*|libudev.so*|libz.so*|libexpat.so*|libuuid.so*|libblkid.so*|libmount.so*|libselinux.so*|libcap.so*) return 0 ;;
		libfontconfig.so*|libfreetype.so*|libharfbuzz.so*|libglib-2.0.so*|libgobject-2.0.so*|libgio-2.0.so*|libgmodule-2.0.so*) return 0 ;;
	esac
	return 1
}

bundle_vlc() {
	local libvlc libdir plugins dest cat pattern file dep base gen
	# (sem "exit" no awk: sair cedo dá SIGPIPE no ldconfig e, com pipefail, o script morria calado — visto no CachyOS)
	libvlc="$(ldconfig -p | awk '$1 == "libvlc.so.5" && !found { print $NF; found = 1 }')"
	if [ -z "$libvlc" ]; then
		echo "Para embutir o VLC, instale-o nesta máquina (Ubuntu/Debian: sudo apt install vlc; Arch/CachyOS: sudo pacman -S vlc) ou use AUDIAL_NO_BUNDLED_VLC=1" >&2
		exit 1
	fi
	libdir="$(dirname "$(readlink -f "$libvlc")")"
	plugins="$libdir/vlc/plugins"
	dest="$APPDIR/usr/lib/vlc"
	rm -rf "$dest"
	mkdir -p "$dest/plugins"
	cp -L "$libdir/libvlc.so.5" "$libdir/libvlccore.so.9" "$dest/"
	# o LibVLCSharp procura "libvlc.so" (sem número)
	ln -sf libvlc.so.5 "$dest/libvlc.so"
	ln -sf libvlccore.so.9 "$dest/libvlccore.so"

	# plugins por pasta: só o que toca/analisa áudio (YouTube em Opus/AAC e músicas do PC em MP3/FLAC/OGG/M4A/WAV)
	for entry in \
		"access:libfilesystem_plugin libhttp_plugin libhttps_plugin" \
		"access_output:libaccess_output_file_plugin" \
		"audio_filter:*" \
		"audio_mixer:*" \
		"audio_output:libamem_plugin libadummy_plugin" \
		"codec:libopus_plugin libfaad_plugin libflac_plugin libmpg123_plugin libmad_plugin libvorbis_plugin libaraw_plugin liblpcm_plugin libadpcm_plugin libspeex_plugin libuleaddvaudio_plugin" \
		"demux:libmkv_plugin libmp4_plugin libogg_plugin libes_plugin libwav_plugin libflacsys_plugin libaiff_plugin libau_plugin libvoc_plugin libdemux_cdg_plugin libmpgv_plugin libps_plugin libts_plugin" \
		"misc:libgnutls_plugin liblogger_plugin" \
		"mux:libmux_wav_plugin" \
		"packetizer:*" \
		"stream_filter:*" \
		"stream_out:libstream_out_transcode_plugin libstream_out_standard_plugin"; do
		cat="${entry%%:*}"
		[ -d "$plugins/$cat" ] || continue
		mkdir -p "$dest/plugins/$cat"
		# os nomes viram lista SEM expandir o "*" aqui (senão o bash troca pelo que houver na pasta atual e a
		# pasta do VLC sai vazia — foi o que tirou o reamostrador speex do AppImage no CachyOS)
		set -f
		local patterns=(${entry#*:})
		set +f
		for pattern in "${patterns[@]}"; do
			for file in "$plugins/$cat"/$pattern.so "$plugins/$cat"/$pattern; do
				[ -f "$file" ] && cp -L "$file" "$dest/plugins/$cat/"
			done
		done
	done
	# sem estes o Audial não abre o som (o speex é pedido por opção; opção de plugin ausente = o VLC não inicia)
	local missing=""
	for need in audio_filter/libspeex_resampler_plugin audio_output/libamem_plugin audio_mixer/libfloat_mixer_plugin \
		access/libfilesystem_plugin access/libhttps_plugin misc/libgnutls_plugin codec/libopus_plugin demux/libmkv_plugin \
		stream_out/libstream_out_transcode_plugin mux/libmux_wav_plugin; do
		[ -f "$dest/plugins/$need.so" ] || missing="$missing $need"
	done
	if [ -n "$missing" ]; then
		echo "Faltam plugins do VLC nesta máquina:$missing" >&2
		echo "  (Ubuntu/Debian: sudo apt install vlc-plugin-base; Arch/CachyOS: sudo pacman -S vlc-plugin-speex vlc-plugins-base)" >&2
		exit 1
	fi
	# AAC sem o faad: aí precisa do avcodec (bem maior, por causa do ffmpeg)
	if [ ! -f "$dest/plugins/codec/libfaad_plugin.so" ] && [ -f "$plugins/codec/libavcodec_plugin.so" ]; then
		cp -L "$plugins/codec/libavcodec_plugin.so" "$dest/plugins/codec/"
	fi

	# bibliotecas de que a libvlc e os plugins dependem (o ldd já lista as dependências das dependências)
	# (o ldd devolve erro para arquivo que não é biblioteca; com pipefail isso pararia o script)
	{ find "$dest" -type f -name '*.so*' -print0 | xargs -0 ldd 2>/dev/null || true; } | awk '/=> \// { print $3 }' | sort -u | while read -r dep; do
		base="$(basename "$dep")"
		bundle_skip "$base" && continue
		[ -e "$dest/$base" ] || cp -L "$dep" "$dest/"
	done

	# cache dos plugins pronto (o AppImage é só leitura: sem ele o VLC varre os plugins a cada abertura)
	gen="$libdir/vlc/vlc-cache-gen"
	[ -x "$gen" ] && LD_LIBRARY_PATH="$dest" "$gen" "$dest/plugins" || echo "Aviso: sem vlc-cache-gen, o VLC vai varrer os plugins ao abrir"

	# prova: o VLC embutido abre com as mesmas opções do NativeAudioPlayer? (precisa de python3; sem ele, só avisa)
	if command -v python3 >/dev/null 2>&1; then
		if ! VLC_PLUGIN_PATH="$dest/plugins" LD_LIBRARY_PATH="$dest" python3 - <<'PY'
import ctypes, sys
vlc = ctypes.CDLL("libvlc.so.5")
vlc.libvlc_new.restype = ctypes.c_void_p
args = [b"--no-video", b"--quiet", b"--audio-resampler=speex_resampler", b"--speex-resampler-quality=10"]
inst = vlc.libvlc_new(len(args), (ctypes.c_char_p * len(args))(*args))
sys.exit(0 if inst else 1)
PY
		then
			echo "O VLC embutido não abriu com as opções do Audial (rode com -vv para ver o motivo)." >&2
			exit 1
		fi
		echo "VLC embutido abre com as opções do Audial: OK"
	else
		echo "Aviso: sem python3, não deu para testar o VLC embutido"
	fi

	echo "VLC embutido: $(find "$dest/plugins" -name '*.so' | wc -l) plugins, $(du -sh "$dest" | cut -f1) (glibc desta máquina: $(ldd --version | head -1 | awk '{print $NF}'))"
}

if [ "${AUDIAL_NO_BUNDLED_VLC:-}" != "1" ]; then
	bundle_vlc
else
	rm -rf "$APPDIR/usr/lib/vlc"
fi

TOOL="$OUT/appimagetool-$APPIMAGETOOL_VERSION-x86_64.AppImage"
if [ ! -x "$TOOL" ]; then
	echo "Baixando o appimagetool $APPIMAGETOOL_VERSION…"
	curl -fL -o "$TOOL" "https://github.com/AppImage/appimagetool/releases/download/$APPIMAGETOOL_VERSION/appimagetool-x86_64.AppImage"
	chmod +x "$TOOL"
	sha256sum "$TOOL"
fi
TARGET="$OUT/Audial-$VERSION-x86_64.AppImage"
# APPIMAGE_EXTRACT_AND_RUN: funciona também no WSL e em contêiner, onde o FUSE não existe
ARCH=x86_64 APPIMAGE_EXTRACT_AND_RUN=1 "$TOOL" --no-appstream "$APPDIR" "$TARGET"
chmod +x "$TARGET"
echo
echo "Pronto: $TARGET ($(du -h "$TARGET" | cut -f1))"
