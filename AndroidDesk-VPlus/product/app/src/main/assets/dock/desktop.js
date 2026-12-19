// SPDX-License-Identifier: GPL-3.0-only
import RFB from "./novnc/core/rfb.js";

let session;
const status = document.getElementById("status");
const login = document.getElementById("login");
function connect(endpoint) {
    session = new RFB(document.getElementById("screen"), endpoint);
    session.scaleViewport = true;
    session.showDotCursor = true;
    session.background = "#081931";
    session.addEventListener("connect", () => {
        status.textContent = "";
        document.title = "connected";
        session.focus();
    });
    session.addEventListener("credentialsrequired", () => login.showModal());
    session.addEventListener("disconnect", () => {
        status.textContent = "连接已断开，请返回桌面后重试";
        document.title = "disconnected";
    });
    session.addEventListener("securityfailure", () => status.textContent = "登录失败，请核对服务端设置");
}
login.querySelector("form").onsubmit = e => {
    e.preventDefault();
    session.sendCredentials({username: document.getElementById("user").value,
                             password: document.getElementById("pass").value});
    document.getElementById("pass").value = "";
    login.close();
};
window.sendKeys = text => {
    if (!session) return;
    for (const c of text) {
        const cp = c.codePointAt(0);
        session.sendKey(cp === 10 ? 0xff0d : cp < 256 ? cp : 0x01000000 + cp);
    }
};
// noVNC's documented raw channel, backed only by this session's private Unix socket.
window.addEventListener("message", e => {
    if (e.data !== "socket" || session || e.ports.length !== 1 ||
        (e.source !== null && e.origin !== location.origin)) return;
    const port = e.ports[0];
    const channel = {
        readyState: "open", binaryType: "arraybuffer", protocol: "binary",
        onerror: null, onmessage: null, onopen: null, onclose: null,
        send(bytes) {
            const data = new Uint8Array(bytes);
            for (let n = 0; n < data.length; n += 16384)
                port.postMessage(btoa(String.fromCharCode(...data.subarray(n,n+16384))));
        },
        close() { this.readyState = "closed"; port.close(); }
    };
    connect(channel);
    port.onmessage = m => {
        const b = Uint8Array.from(atob(m.data), c => c.charCodeAt(0));
        channel.onmessage({data: b.buffer});
        port.postMessage("ack");
    };
});
window.remote = url => { if(!session && url.startsWith("wss://")) connect(url); };
document.title = "ready";

