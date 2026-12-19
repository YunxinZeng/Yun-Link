// SPDX-License-Identifier: GPL-3.0-only
"use strict";

const display = document.getElementById("screen");
const note = document.getElementById("note");
const args = new URLSearchParams(location.search);
const mode = args.get("mode");
const tiny = mode === "tiny";
let vm, stopped = false, terminalReady = false, opening = false;

function fail() {
    if (stopped) return;
    stopped = true;
    note.textContent = "虚拟机未能继续运行。请确认镜像可读、系统 WebView 已更新并尝试减少内存。";
    note.hidden = false;
    if (vm && vm.is_running()) vm.stop();
}
window.addEventListener("error", fail);
window.addEventListener("unhandledrejection", fail);

function fit() {
    if (!display.offsetWidth || !display.offsetHeight) return;
    const ratio = Math.min(innerWidth / display.offsetWidth, innerHeight / display.offsetHeight);
    display.style.transform = "scale(" + ratio + ")";
}
window.addEventListener("resize", fit);
new ResizeObserver(fit).observe(display);

function boot() {
    const config = {
        wasm_path: "v86.wasm",
        bios: {url: "seabios.bin"},
        vga_bios: {url: "vgabios.bin"},
        memory_size: Number(args.get("ram")) * 1024 * 1024,
        vga_memory_size: 8 * 1024 * 1024,
        screen: {container: display},
        disable_speaker: true,
        autostart: true
    };
    if (tiny) {
        config.cdrom = {url:"tiny.iso"};
    } else {
        const size = Number(args.get("size"));
        config[mode === "hda" ? "hda" : "cdrom"] = {
            url: "disk", size, async: size > 32 * 1024 * 1024
        };
    }
    vm = new V86(config);
    vm.add_listener("download-error", fail);
    let graphicsTimer;
    vm.add_listener("screen-set-size", ([w,h,depth]) => {
        clearTimeout(graphicsTimer);
        terminalReady = false;
        if (tiny && w === 1024 && h === 768 && depth) {
            graphicsTimer = setTimeout(() => { terminalReady = true; }, 2500);
        }
    });
    vm.add_listener("emulator-started", async () => {
        if (stopped) { vm.stop(); return; }
        note.hidden = true;
        // Skip only the locked TinyCore CD's own one-minute boot-menu timer.
        if (tiny && await vm.wait_until_vga_screen_contains(/Boot TinyCore/, {timeout_msec:15000})) {
            vm.keyboard_send_keys([13]);
        }
    });
    setTimeout(() => { if (!note.hidden) fail(); }, 45000);
}

// The pinned Tiny Core live CD opens its Applications menu with Alt+F1.
// Only user-initiated on that CD. Never send shortcuts to imported media.
function terminal() {
    if (!tiny || !terminalReady || opening || !vm || !vm.is_running()) return false;
    opening = true;
    (async () => {
        try {
            await vm.keyboard_send_scancodes([56,59,187,184], 45);
            await new Promise(r => setTimeout(r, 300));
            await vm.keyboard_send_keys([40,39,13], 250);
        } finally {
            opening = false;
        }
    })();
    return true;
}

function keys(sequence) {
    if (vm && vm.is_running()) vm.keyboard_send_keys(sequence);
}
async function sendText(s, enter) {
    if (!vm || !vm.is_running()) return;
    await vm.keyboard_send_text(s, 30);
    if (enter) keys([13]);
}

// Use the upstream relative pointer. A tap clicks at the guest pointer, not
// at the host finger position. Suppress Android's synthetic mouse movement.
async function clickMouse(button) {
    for (const type of ["mousedown","mouseup"]) {
        const e = new MouseEvent(type, {button, bubbles:true, cancelable:true});
        Object.defineProperty(e, "which", {value: button + 1});
        display.dispatchEvent(e);
        await new Promise(r => setTimeout(r, 85));
    }
}
let tap = null;
display.addEventListener("touchstart", e => {
    tap = e.touches.length === 1 ? e.touches[0] : null;
}, {passive:true});
display.addEventListener("touchmove", e => {
    const p = e.touches[0];
    if (tap && Math.hypot(p.clientX - tap.clientX, p.clientY - tap.clientY) > 6) tap = null;
}, {passive:true});
display.addEventListener("touchcancel", () => { tap = null; });
display.addEventListener("touchend", e => {
    if (e.cancelable) e.preventDefault();
    if (tap && !e.touches.length) setTimeout(() => clickMouse(0), 0);
    tap = null;
}, {passive:false});

boot();
