#!/bin/sh
# Run under the packaged PRoot, using only the per-app guest root. No TCP listener.
unset LD_LIBRARY_PATH LD_PRELOAD PROOT_LOADER PROOT_TMP_DIR
export PATH=/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin
export HOME=/root DISPLAY=:38 LANG=C.UTF-8 TMPDIR=/tmp TERM=xterm XAUTHORITY=/tmp/.authority
umask 077
mkdir -p /tmp/.X11-unix /var/tmp /var/cache/fontconfig /var/lib/xkb /run /root/.fluxbox
rm -f /tmp/.X38-lock /tmp/.X11-unix/X38 /tmp/dock.sock
if ! [ -f /usr/share/fonts/misc/fonts.dir ]; then mkfontdir /usr/share/fonts/misc; fi
echo "YUN: $(uname -m) Alpine $(cat /etc/alpine-release)"
gl=-extension
if [ "$YUN_WINDOWS" = 1 ]; then
    export LIBGL_ALWAYS_SOFTWARE=1 GALLIUM_DRIVER=llvmpipe
    gl=+extension
fi
Xvnc -nolock "$DISPLAY" -geometry "$YUN_GEOMETRY" -depth 24 -dpi 110 -desktop "Yun Link" -nolisten tcp \
    -auth "$XAUTHORITY" -rfbport -1 -rfbunixpath /tmp/dock.sock -rfbunixmode 0600 \
    -SecurityTypes None -extension MIT-SHM "$gl" GLX -fp /usr/share/fonts/misc -alwaysshared &
server=$!
trap 'kill "$server" 2>/dev/null; exit' EXIT TERM INT
i=0
while ! xrandr --current >/dev/null 2>&1; do
    kill -0 "$server" 2>/dev/null || exit 72
    i=$((i+1)); [ "$i" -lt 120 ] || exit 73
    sleep .1
done
xsetroot -solid '#163350'
if ! [ -f /root/.fluxbox/menu ]; then
cat > /root/.fluxbox/menu <<'EOF'
[begin] (Yun Link)
[exec] (Terminal) {xterm -fa monospace -fs 13}
[exec] (Editor) {nedit}
[exec] (Calculator) {xcalc}
[exec] (Clock) {xclock}
[exec] (XEyes) {xeyes}
[end]
EOF
fi
if [ ! -e /root/.fluxbox/apps ]; then
    printf '%s\n' '[app] (name=xterm)' '  [Maximized] {yes}' '[end]' '[app] (class=NEdit)' '  [Maximized] {yes}' '[end]' > /root/.fluxbox/apps
fi
fluxbox &
sleep .35
# Match only the requested process class inside this private X11 session.
# Ask the window manager to fill the screen once. Popups and system dialogs stay independent.
maximize_program() {
    command -v xdotool >/dev/null || return
    (
        i=0
        while [ "$i" -lt 90 ]; do
            sleep 1
            i=$((i+1))
            active=$(xdotool getactivewindow 2>/dev/null) || continue
            props=$(xprop -id "$active" WM_CLASS _NET_WM_WINDOW_TYPE 2>/dev/null) || continue
            case "$props" in *DIALOG*|*SPLASH*|*UTILITY*) continue ;; esac
            case "$(printf '%s' "$props" | tr '[:upper:]' '[:lower:]')" in
                *"\"$1\""*) xdotool windowstate --add FULLSCREEN "$active" 2>/dev/null; break ;;
            esac
        done
    ) </dev/null >/dev/null 2>&1 &
}
echo "YUN: X11 ready"
while read -r program arg; do
    case "$program" in
        shell) xterm -fullscreen -title 'Yun Link  /  Alpine Linux' -geometry 80x24+54+58 -bg '#10213a' -fg '#b5ffea' -fa monospace -fs 13 & ;;
        editor) nedit & maximize_program nedit ;;
        clock) xclock -geometry 320x320 & maximize_program xclock ;;
        calc) xcalc -geometry 345x430 & maximize_program xcalc ;;
        eyes) xeyes -geometry 280x190 & maximize_program xeyes ;;
        folder)
            case "$arg" in ''|*[!a-f0-9]*) continue;; esac
            dir="/root/Applications/$arg"
            name=$(cat "$dir.entry") || continue
            case "$name" in ""|*/*|*\\*) continue;; esac
            maximize_program "$(printf '%s' "$name" | tr '[:upper:]' '[:lower:]')"
            (cd "$dir" && exec xterm -fullscreen -hold -title 'Windows / Wine' -fa monospace -fs 13 -e /bin/sh /root/.yun-wine "./$name") & ;;
        windows|msi)
            case "$arg" in ''|*[!a-f0-9]*) continue;; esac
            if [ "$program" = msi ]; then
                xterm -fullscreen -hold -title 'Windows Installer / Wine' -fa monospace -fs 13 -e /bin/sh /root/.yun-wine msiexec /i "/root/Applications/$arg.msi" &
            else
                maximize_program "$arg.exe"
                xterm -fullscreen -hold -title 'Windows / Wine' -fa monospace -fs 13 -e /bin/sh /root/.yun-wine "/root/Applications/$arg.exe" &
            fi ;;
        script|binary)
            case "$arg" in ''|*[!a-f0-9]*) continue;; esac
            path="/root/Applications/$arg"
            if [ "$program" = script ]; then
                xterm -fullscreen -hold -title 'Yun Link / sh' -fa monospace -fs 13 -e /bin/sh "$path" &
            else
                xterm -fullscreen -hold -title 'Yun Link / ARM64' -fa monospace -fs 13 -e "$path" &
            fi ;;
        quit) exit 0 ;;
    esac
done

