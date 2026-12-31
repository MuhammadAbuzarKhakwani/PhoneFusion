// Builds PhoneFusion-OS-presentation.pptx and speaker-script.md from the content in this file.
//
//   npm install            (once, in this folder: installs pptxgenjs)
//   node build-deck.js     (writes the .pptx and the speaker script beside this file)
//   powershell -ExecutionPolicy Bypass -File build.ps1   (the same, plus a PDF through PowerPoint)
//
// Screenshots and the numbered callouts drawn on them are data: see screenshots.json. A slide whose
// screenshot is not usable yet carries a marked placeholder and the planned key.
//
// Colour code, the same on every slide (the legend is in the footer of the layout):
//   teal box = process, violet box = thread, blue box = phone side, solid arrow = pipe, dashed arrow = socket,
//   green = measured or live, amber = demonstration or simulated, red = failure / blocked / refused,
//   white numbered dot = a step in a sequence, pink numbered dot = a callout on a real screenshot.

const fs = require("fs");
const path = require("path");
const { spawnSync } = require("child_process");
const pptxgen = require("pptxgenjs");

const HERE = __dirname;
const OUT = path.join(HERE, (process.env.PF_DECK_NAME || "PhoneFusion-OS-presentation") + ".pptx"); // PF_DECK_NAME: another file name, for when the deck is open in PowerPoint
const SCRIPT_OUT = path.join(HERE, "speaker-script.md");
const SHOTS = JSON.parse(fs.readFileSync(path.join(HERE, "screenshots.json"), "utf8"));
try { spawnSync("python", [path.join(HERE, "crop-assets.py")], { stdio: "ignore" }); } catch (e) { /* crops already in assets/crops are used */ }

const K = {
	bg: "0A1020", panel: "121B2E", panel2: "1A2640", line: "2F4061",
	text: "E8EEF8", muted: "A3B3CB",
	acc: "2FD3C2", thr: "B8A1FF", blue: "6AA5FF", amber: "F4B740", red: "F47983", green: "6FDB93", call: "FF6FB5",
	white: "FFFFFF",
};
const THEME = {
	name: "PhoneFusion Console",
	colors: { dk1: K.bg, lt1: K.text, dk2: K.panel, lt2: K.muted, accent1: K.acc, accent2: K.blue, accent3: K.amber,
		accent4: K.red, accent5: K.green, accent6: K.thr, hlink: K.blue, folHlink: K.muted },
};
const BODY = "Calibri";
const MONO = "Consolas";
const W = 13.333, MX = 0.6;
const CW = W - 2 * MX;
const RIGHT = W - MX;

const pres = new pptxgen();
pres.layout = "LAYOUT_WIDE";
pres.author = "PhoneFusion";
pres.company = "PhoneFusion";
pres.title = "PhoneFusion: an Android phone on a Windows laptop, explained as an operating system";
pres.subject = "Operating systems project presentation";
pres.theme = { headFontFace: BODY, bodyFontFace: BODY };

// The legend that sits in the footer of every content slide.
function legendObjects() {
	const out = [];
	const y = 7.06, f = { fontFace: MONO, fontSize: 9.5, color: K.muted, margin: 0 };
	let x = 2.55;
	const box = (color, label, w) => {
		out.push({ rect: { x, y: y + 0.03, w: 0.2, h: 0.14, fill: { color: K.bg }, line: { color, width: 1.25 } } });
		out.push({ text: { text: label, options: Object.assign({ x: x + 0.27, y, w, h: 0.2 }, f) } });
		x += 0.27 + w + 0.2;
	};
	const ln = (dash, label, w) => {
		out.push({ line: { x, y: y + 0.1, w: 0.3, h: 0, line: { color: K.text, width: 1.25, dashType: dash } } });
		out.push({ text: { text: label, options: Object.assign({ x: x + 0.37, y, w, h: 0.2 }, f) } });
		x += 0.37 + w + 0.2;
	};
	const tag = (color, label, w) => {
		out.push({ rect: { x, y: y + 0.03, w: 0.14, h: 0.14, fill: { color }, line: { color, width: 0 } } });
		out.push({ text: { text: label, options: Object.assign({ x: x + 0.21, y, w, h: 0.2 }, f) } });
		x += 0.21 + w + 0.2;
	};
	box(K.acc, "program", 0.6); box(K.thr, "thread", 0.52); box(K.blue, "phone side", 0.85);
	ln("solid", "pipe", 0.36); ln("dash", "network link", 1.0);
	tag(K.green, "measured", 0.7); tag(K.amber, "demo or calculated", 1.5);
	return out;
}

pres.defineSlideMaster({ title: "TITLE", background: { color: K.bg }, objects: [] });
pres.defineSlideMaster({
	title: "CONTENT",
	background: { color: K.bg },
	objects: [
		{ placeholder: { options: { name: "title", type: "title", x: MX, y: 0.66, w: CW, h: 0.5, fontFace: BODY, fontSize: 26, bold: true,
			color: K.text, align: "left", valign: "top", margin: 0 }, text: "" } },
		{ text: { text: "PhoneFusion", options: { x: MX, y: 7.05, w: 1.6, h: 0.22, margin: 0, fontFace: MONO, fontSize: 10, color: K.muted } } },
	].concat(legendObjects()),
	slideNumber: { x: 12.03, y: 7.05, w: 0.7, h: 0.22, fontFace: MONO, fontSize: 10, color: K.muted, align: "right" },
});

// ---------------------------------------------------------------------------------------------
// Drawing helpers
// ---------------------------------------------------------------------------------------------
function T(s, text, x, y, w, h, o = {}) {
	s.addText(text, Object.assign({ x, y, w, h, margin: 0, isTextBox: true, fontFace: BODY, fontSize: 14, color: K.text, valign: "top", align: "left" }, o));
}
function M(s, text, x, y, w, h, o = {}) { T(s, text, x, y, w, h, Object.assign({ fontFace: MONO, fontSize: 11, color: K.muted }, o)); }
function panel(s, x, y, w, h, o = {}) {
	s.addShape(pres.ShapeType.roundRect, { x, y, w, h, rectRadius: o.r === undefined ? 0.07 : o.r,
		fill: { color: o.fill || K.panel }, line: { color: o.line || K.line, width: o.lw || 1, dashType: o.dash || "solid" } });
}
function frame(s, x, y, w, h, o = {}) {
	s.addShape(pres.ShapeType.roundRect, { x, y, w, h, rectRadius: o.r === undefined ? 0.07 : o.r,
		fill: { color: K.bg, transparency: 100 }, line: { color: o.line || K.line, width: o.lw || 1, dashType: o.dash || "solid" } });
}
function node(s, x, y, w, h, title, sub, o = {}) {
	panel(s, x, y, w, h, o);
	const runs = [{ text: title, options: { bold: true, fontSize: o.fs || 13, color: o.color || K.text, breakLine: !!sub } }];
	if (sub) runs.push({ text: sub, options: { fontSize: o.sfs || 10.5, color: o.subColor || K.muted, fontFace: o.subMono ? MONO : BODY } });
	s.addText(runs, { x, y, w, h, margin: 0.05, isTextBox: true, fontFace: BODY, align: o.align || "center", valign: "middle" });
}
const proc = (s, x, y, w, h, t, sub, o = {}) => node(s, x, y, w, h, t, sub, Object.assign({ line: K.acc, lw: 1.5 }, o));
const thread = (s, x, y, w, h, t, sub, o = {}) => node(s, x, y, w, h, t, sub, Object.assign({ line: K.thr, lw: 1.5, r: 0.2 }, o));
const phoneBox = (s, x, y, w, h, t, sub, o = {}) => node(s, x, y, w, h, t, sub, Object.assign({ line: K.blue, lw: 1.5 }, o));
function pill(s, x, y, w, h, text, color, o = {}) {
	s.addShape(pres.ShapeType.roundRect, { x, y, w, h, rectRadius: h / 2, fill: { color: o.fill || K.panel }, line: { color, width: 1.25, dashType: o.dash || "solid" } });
	s.addText(text, { x, y, w, h, margin: 0, isTextBox: true, fontFace: o.body ? BODY : MONO, fontSize: o.fs || 10.5, color: o.color || K.text, align: "center", valign: "middle" });
}
function arrow(s, x1, y1, x2, y2, o = {}) {
	s.addShape(pres.ShapeType.line, { x: Math.min(x1, x2), y: Math.min(y1, y2), w: Math.abs(x2 - x1), h: Math.abs(y2 - y1),
		flipH: x2 < x1, flipV: y2 < y1,
		line: { color: o.color || K.muted, width: o.w || 1.5, dashType: o.dash || "solid",
			endArrowType: o.head === false ? "none" : "triangle", beginArrowType: o.both ? "triangle" : "none" } });
}
const pipe = (s, x1, y1, x2, y2, o = {}) => arrow(s, x1, y1, x2, y2, Object.assign({ color: K.text }, o));
const sock = (s, x1, y1, x2, y2, o = {}) => arrow(s, x1, y1, x2, y2, Object.assign({ color: K.text, dash: "dash" }, o));
function chip(s, label, color, x, y, w, o = {}) {
	const cw = w || Math.max(1.1, 0.105 * label.length + 0.3);
	const cx = x === undefined ? RIGHT - cw : x;
	const cy = y === undefined ? 0.36 : y;
	s.addShape(pres.ShapeType.roundRect, { x: cx, y: cy, w: cw, h: 0.3, rectRadius: 0.15, fill: { color: K.bg }, line: { color, width: 1, dashType: o.dash || "solid" } });
	s.addText(label, { x: cx, y: cy, w: cw, h: 0.3, margin: 0, isTextBox: true, fontFace: MONO, fontSize: 10.5, bold: true, color, align: "center", valign: "middle" });
	return cw;
}
// A white numbered dot: one step of a sequence.
function step(s, n, x, y, d = 0.3) {
	s.addShape(pres.ShapeType.ellipse, { x, y, w: d, h: d, fill: { color: K.text }, line: { color: K.text, width: 0 } });
	s.addText(String(n), { x, y, w: d, h: d, margin: 0, isTextBox: true, fontFace: MONO, fontSize: d > 0.33 ? 13 : 10.5, bold: true, color: K.bg, align: "center", valign: "middle" });
}
function big(s, value, label, x, y, w, o = {}) {
	T(s, value, x, y, w, 0.8, { fontSize: o.size || 40, bold: true, color: o.color || K.green, fontFace: BODY });
	T(s, label, x, y + (o.gap || 0.78), w, o.lh || 0.7, { fontSize: o.lfs || 13, color: K.muted });
}
function laptop(s, x, y, w, o = {}) {
	panel(s, x, y, w, w * 0.6, { r: 0.04, line: o.line || K.line, fill: o.fill || K.panel2 });
	panel(s, x - w * 0.06, y + w * 0.6 + 0.04, w * 1.12, 0.07, { fill: K.line, line: K.line, r: 0.5 });
}
function phoneShape(s, x, y, h, o = {}) { panel(s, x, y, h * 0.5, h, { r: 0.14, line: o.line || K.blue, lw: 1.25, fill: o.fill || K.panel2 }); }

function imageSize(file) {
	const b = fs.readFileSync(file);
	if (b[0] === 0x89 && b[1] === 0x50) return { w: b.readUInt32BE(16), h: b.readUInt32BE(20) };
	if (b[0] === 0xff && b[1] === 0xd8) {
		let i = 2;
		while (i < b.length) {
			if (b[i] !== 0xff) { i++; continue; }
			const m = b[i + 1];
			if (m >= 0xc0 && m <= 0xcf && m !== 0xc4 && m !== 0xc8 && m !== 0xcc) return { w: b.readUInt16BE(i + 7), h: b.readUInt16BE(i + 5) };
			i += 2 + b.readUInt16BE(i + 2);
		}
	}
	return null;
}

// ---------------------------------------------------------------------------------------------
// Screenshots with numbered callouts (data in screenshots.json)
// ---------------------------------------------------------------------------------------------
const PENDING = []; // what is still a placeholder, for the report at the end of the build
function resolveShot(id) {
	const shot = SHOTS[id];
	if (!shot) throw new Error("screenshots.json has no entry " + id);
	for (const cand of shot.use || []) {
		const src = path.join(HERE, cand.file);
		if (!fs.existsSync(src)) continue;
		const isNew = cand.file.replace(/\\/g, "/").startsWith("assets/app/");
		if (isNew && !cand.reviewed) { console.log(`[screenshots] ${cand.file} not used for "${id}": ${cand.note || "not marked reviewed"}`); continue; }
		if (!cand.plain && !(cand.callouts || []).length) { console.log(`[screenshots] ${cand.file} has no callouts for "${id}": not used`); continue; }
		let img = src;
		if (cand.crop_px) {
			img = path.join(HERE, "assets", "crops", `${id}--${path.basename(cand.file).replace(/\.[^.]+$/, "")}.png`);
			if (!fs.existsSync(img)) { console.log(`[screenshots] crop missing for "${id}" (run python crop-assets.py)`); continue; }
		}
		return { img, cand, shot };
	}
	return null;
}
// Draws the screenshot in the box with its callouts, or a marked placeholder. Returns the key items.
function annotate(s, id, box, alt) {
	const r = resolveShot(id);
	const shot = SHOTS[id];
	if (!r) {
		const names = (shot.use || []).filter((c) => c.file.includes("assets/app/")).map((c) => path.basename(c.file));
		frame(s, box.x, box.y, box.w, box.h, { line: K.amber, dash: "dash" });
		T(s, "Placeholder: screenshot pending", box.x, box.y + box.h / 2 - 0.45, box.w, 0.45, { fontSize: box.w > 6 ? 24 : 14, bold: true, color: K.amber, align: "center", valign: "middle" });
		M(s, (names[0] || id) + (box.w > 6 ? "  then fill in its callouts in screenshots.json" : ""), box.x + 0.1, box.y + box.h / 2 + 0.05, box.w - 0.2, 0.5, { align: "center", fontSize: box.w > 6 ? 12 : 9.5, color: K.text });
		PENDING.push({ id, file: names[0] || id });
		return { placeholder: true, items: (shot.planned || []).map((p, i) => Object.assign({ n: i + 1 }, p)) };
	}
	const { img, cand } = r;
	const calls = cand.callouts || [];
	const used = (side) => calls.some((c) => (c.side || "r") === side);
	const pad = { t: used("t") ? 0.42 : 0.1, b: used("b") ? 0.42 : 0.1, l: used("l") ? 0.42 : 0.1, r: used("r") ? 0.42 : 0.1 };
	const d = imageSize(img) || { w: 16, h: 9 };
	const aw = box.w - pad.l - pad.r, ah = box.h - pad.t - pad.b;
	const k = Math.min(aw / d.w, ah / d.h);
	const iw = d.w * k, ih = d.h * k;
	const ix = box.x + pad.l + (aw - iw) / 2, iy = box.y + pad.t + (ah - ih) / 2;
	const light = cand.theme !== "dark";
	s.addShape(pres.ShapeType.roundRect, { x: ix - pad.l, y: iy - pad.t, w: iw + pad.l + pad.r, h: ih + pad.t + pad.b, rectRadius: 0.05,
		fill: { color: light ? K.white : K.panel }, line: { color: K.line, width: 1 } });
	s.addImage({ path: img, x: ix, y: iy, w: iw, h: ih, altText: alt || "Screenshot of the running app" });
	const D = 0.27, gap = 0.1;
	for (const c of calls) {
		const [px, py, pw, ph] = c.px;
		const rx = ix + px * k, ry = iy + py * k, rw = pw * k, rh = ph * k;
		s.addShape(pres.ShapeType.rect, { x: rx, y: ry, w: rw, h: rh, fill: { color: K.call, transparency: 100 }, line: { color: K.call, width: 1.5 } });
		const side = c.side || "r", sh = c.shift === undefined ? 0.5 : c.shift;
		let cx, cy, ex, ey; // dot centre, and the point on the region it is tied to
		if (c.dot_px) { cx = ix + c.dot_px[0] * k; cy = iy + c.dot_px[1] * k; ex = cx; ey = cy; }
		else if (side === "t") { cx = rx + rw * sh; cy = ry - gap - D / 2; ex = cx; ey = ry; }
		else if (side === "b") { cx = rx + rw * sh; cy = ry + rh + gap + D / 2; ex = cx; ey = ry + rh; }
		else if (side === "l") { cx = rx - gap - D / 2; cy = ry + rh * sh; ex = rx; ey = cy; }
		else { cx = rx + rw + gap + D / 2; cy = ry + rh * sh; ex = rx + rw; ey = cy; }
		if (!c.dot_px) arrow(s, cx, cy, ex, ey, { color: K.call, head: false, w: 1.25 });
		s.addShape(pres.ShapeType.ellipse, { x: cx - D / 2, y: cy - D / 2, w: D, h: D, fill: { color: K.call }, line: { color: K.bg, width: 0.75 } });
		s.addText(String(c.n), { x: cx - D / 2, y: cy - D / 2, w: D, h: D, margin: 0, isTextBox: true, fontFace: MONO, fontSize: 10.5, bold: true, color: K.bg, align: "center", valign: "middle" });
	}
	return { placeholder: false, items: calls };
}
// The key to a screenshot's callouts: number, what the region is, the OS idea it shows.
function key(s, res, x, y, w, o = {}) {
	const items = res.items, cols = o.cols || 1, rows = Math.ceil(items.length / cols), rowH = o.rowH || 0.4, cw = w / cols, D = 0.27;
	items.forEach((it, i) => {
		const kx = x + Math.floor(i / rows) * cw, ky = y + (i % rows) * rowH;
		const dy = o.twoLine ? ky + 0.02 : ky + (rowH - D) / 2;
		s.addShape(pres.ShapeType.ellipse, { x: kx, y: dy, w: D, h: D, fill: { color: res.placeholder ? K.bg : K.call }, line: { color: res.placeholder ? K.amber : K.call, width: 1, dashType: res.placeholder ? "dash" : "solid" } });
		s.addText(String(it.n), { x: kx, y: dy, w: D, h: D, margin: 0, isTextBox: true, fontFace: MONO, fontSize: 10.5, bold: true, color: res.placeholder ? K.amber : K.bg, align: "center", valign: "middle" });
		if (o.twoLine) {
			T(s, it.label, kx + 0.37, ky, cw - 0.5, 0.28, { fontSize: o.fs || 12.5, bold: true });
			M(s, it.idea, kx + 0.37, ky + 0.27, cw - 0.5, 0.22, { fontSize: 10, color: K.acc });
		} else {
			T(s, [{ text: it.label, options: { bold: true } }, { text: "   " + it.idea, options: { fontFace: MONO, fontSize: 10, color: K.acc } }],
				kx + 0.37, ky, cw - 0.45, rowH, { fontSize: o.fs || 12, valign: "middle" });
		}
	});
}

// ---------------------------------------------------------------------------------------------
// Slide bookkeeping
// ---------------------------------------------------------------------------------------------
// Title, the one point (read aloud, it explains the slide), and at most three short lines to add.
const TALK = {
	"Title": ["PhoneFusion", "This app lets you use an Android phone from a Windows laptop.",
		["Introduce the three presenters.", "We will show what it does, how it is built, and real numbers."],
		"What is it? One window on the laptop. You open the phone, click and type on it, and send files to it. Why is it an operating systems project? Because the app starts helper programs, lets them talk, and starts them again if they stop."],
	"The problem and the idea": ["The problem and the idea", "Windows has no built-in way to use an Android phone. PhoneFusion adds one.",
		["A Mac shows an iPhone in a window. Windows has nothing like that for every Android phone.", "PhoneFusion puts the phone in a window on the laptop."],
		"Is it impossible on Windows? No. Some tools exist. One works only on some phone models. Another shows the screen but does nothing more. The missing part is everything around the screen. Did you write the screen part? No. The screen picture comes from a free open-source viewer. We did not change it. We built the layer around it."],
	"What you can do": ["What you can do with it", "You see the phone on the laptop and use it like a phone.",
		["Six things. The phone's screen is in a window. You click, type and swipe.", "After the first time you need no cable. The laptop's fingerprint reader opens the phone.", "You hear the phone on the laptop, and you can send files to it."],
		"Is all of it tested? Yes, on one phone and one laptop. The sound was checked by ear, not with a tool. The swipes were checked by replaying recorded swipes. Can the phone send files to the laptop? Not yet. Files go from the laptop to the phone only. What about phone calls? Not finished, and switched off."],
	"Architecture": ["How it is built", "One main program starts five helper programs to reach the phone.",
		["On the left is the laptop. On the right, in blue, is the phone.", "The main program is the parent process. The helpers are child processes.", "White arrows are pipes. A pipe is a tube that carries data between two programs."],
		"What does each helper do? The debug bridge is the link to the phone. The mirror shows the phone screen; it is open source and not changed. Touch sends your touches. Agent reads numbers from the phone, like how busy it is. File sends one file. What is the box around the helpers? A job object. If the main program closes, Windows closes every helper in the box. Nothing is left behind. What is the dashed line? A network link, called a socket. Every 2 seconds a small 'I am alive' message goes through it. That message is called a heartbeat. What are the violet shapes? Threads. They are workers inside the main program."],
	"How the phone connects": ["How the phone connects", "You plug the cable in once. After that it connects over Wi-Fi by itself.",
		["Follow the four steps.", "On Wi-Fi a touch shows in 84 ms. By cable it is 75 ms.", "After the phone restarts, the cable is needed once again."],
		"Why is the cable needed the first time? The phone must be asked to accept Wi-Fi connections, and that can only be done over the cable. Why again after a restart? The phone forgets that setting when it restarts. Is Wi-Fi safe? A laptop the phone has not approved gets a question on the phone, not access. What does the button do? It looks for the phone on the Wi-Fi and connects to it. What if I pull the cable out while using it? The session carried on after about 1 second."],
	"One swipe": ["One swipe, step by step", "Your swipe goes to the phone. The new picture comes back in about 75 ms.",
		["Follow the five numbers.", "The swipe travels through a pipe to a helper, then to the phone.", "The phone changes its screen and the picture comes back to the window."],
		"How was 75 ms measured? We sent 30 touches and timed each one until the picture changed. 75 ms is the middle value, by cable. Over Wi-Fi it is 84 ms. Is it really five steps? Inside there are thirteen small steps: the touchpad, two workers, a pipe, the touch helper, the phone's link, the helper on the phone, the app, the screen, the video maker, the sender, the mirror, and the window. What is a pipe? A tube that carries data from one program to another."],
	"Phone-like swipes": ["Swipes that feel like a phone", "The touchpad keeps moving after your fingers leave. PhoneFusion lifts the finger in time.",
		["Before: the touchpad went on gliding, so pages were skipped.", "After: the finger is lifted when yours leave. One swipe moves one page."],
		"What is the glide? After your fingers leave, Windows keeps sending movement for up to 0.8 seconds so that scrolling feels smooth. That adds 5 to 10 times more movement than your fingers made. Why is that a problem? The phone thought the finger was still moving, so it skipped pages. How did you fix it? PhoneFusion sends a real finger touch to the phone and lifts it when your fingers leave. How was it tested? By replaying recorded swipes on the real phone: one page for each swipe, 6 of 6, and 14 of 14 in a longer test. It has not yet been checked by hand with this version."],
	"Fingerprint unlock": ["Unlocking with the laptop's fingerprint", "Your finger on the laptop opens the phone in about 1.5 seconds.",
		["Follow the four steps.", "The laptop checks your finger. Then PhoneFusion types the phone's PIN for you."],
		"Is the fingerprint sent to the phone? No. A fingerprint never leaves its device. The laptop checks your finger, and that unlocks the saved PIN. Where is the PIN kept? On the laptop, locked (encrypted). It can only be opened after the laptop checks your finger. Is that safe? Anyone who can pass the laptop's fingerprint or sign-in check can open the phone, so it is a choice you make. Why is the PIN pad black in the window? Android hides the PIN pad from every screen capture. Does it always work? It worked in real use. The first two fast tries once failed, so a slower way is kept as a backup."],
	"Keeps itself running": ["It keeps itself running", "Helpers are watched and started again if they stop. This is process management.",
		["On top is what happens when a helper stops.", "Below is the app's own record. A new helper was running 427 ms after the stop."],
		"How does the main program know a helper stopped? One worker waits for each helper and reads its end number, the exit code. What if it keeps failing? The wait gets a little longer each time. After more than 5 failures in a minute, the app gives up and says so. How long until I see the phone again? About 2 seconds, because the picture must start again. What if the main program itself closes? All helpers are in one box, called a job object. Windows closes them all, so nothing is left behind."],
	"Results, limits, demo": ["Results, limits, and the live demo", "These are the real results and the limits. Now the live demo.",
		["All numbers were measured on one phone and one laptop.", "Now we will show six things on the real phone."],
		"Does it work on every phone? We tested one phone and one laptop only. Other phones should work, but that is not proven. What must be done on the phone first? Switch on USB debugging once. What about phone calls? Not finished, and switched off. What if the phone is not here for the demo? The app has a preview mode with stand-in programs, and it says so on screen."],
	"Backup: the operating-system side": ["For questions: the operating-system side", "These operating-system ideas are inside the project.", [],
		"Scheduling: files sent to the phone take turns on one link. Seven rules can be chosen; the usual one sends the file with the least left first, so a small file can go before a big one. In one measured run the average wait was 1.26 seconds. Deadlock: two locks are always taken in the same order, so two workers cannot wait for each other. In real use nothing got stuck. Memory: 29 boxes of the same size are made once and used again; at most 21 were in use, and sending a 120 MB file did not change the memory used. Bounded buffer: a waiting area with two places between workers; when it is full the first worker waits. Monitor page: it shows the helpers, the pipes, the file queue and the phone's numbers live. What did you not use? The Banker's algorithm, first fit, best fit, worst fit, and disk scheduling: this program does not need them. A readers-writer lock and a page-replacement cache are written and tested, but no feature uses them yet. How is it tested? There are 208 tests for the laptop side and 19 for the phone side. That is a count of the code; run them before the talk to say how many pass."],
	"Backup: built on": ["Built on", "The screen picture comes from open-source software, not changed. The rest is ours.", [],
		"Which software? scrcpy 5.2 by Genymobile, under the Apache License 2.0. It comes with the Android Debug Bridge, FFmpeg and SDL. PhoneFusion starts it as a helper program and does not change it. The laptop app uses .NET 10, the phone side uses Kotlin, and the messages use Protocol Buffers. On the gap: Microsoft's Phone Link mirrors the screen only on selected phone models, and scrcpy mirrors any phone but is a bare command-line viewer."],
};
const WORDS = [
	["process", "a program that is running"],
	["parent process", "the main program that starts the others"],
	["child process", "a helper program started by the main program"],
	["thread", "a worker inside a program; one program can have many"],
	["pipe", "a tube that carries data from one program to another"],
	["socket", "a network link between two programs"],
	["heartbeat", "a small 'I am alive' message sent again and again"],
	["job object", "a Windows box that holds the helpers; when it closes, they all close"],
	["exit code", "the number a program gives when it ends; 0 means it ended well"],
	["back-off", "waiting a little longer before each new try"],
	["process management", "starting programs, watching them, and starting them again"],
	["USB debugging", "a phone setting that lets a computer control the phone"],
	["PIN", "the number you type to open the phone"],
	["encrypted", "stored locked, so it cannot be read without the key"],
	["glide", "movement the touchpad keeps sending after your fingers leave"],
	["scheduling", "choosing who goes next"],
	["deadlock", "two workers stuck, each waiting for the other"],
	["lock", "a key that only one worker can hold at a time"],
	["bounded buffer", "a waiting area with a fixed number of places"],
	["buffer pool", "a fixed set of memory boxes, used again and again"],
	["kernel", "the core of an operating system; it decides who may do what"],
	["median", "the middle value when the numbers are put in order"],
	["ms", "millisecond; 1000 ms is one second"],
];
const SCRIPT = [];
const WPM = 145; // speaking rate the timings assume
let currentSection = null;
function section(title) { pres.addSection({ title }); currentSection = title; }
function slide(meta) {
	const talk = TALK[meta.label];
	if (!talk) throw new Error("no TALK entry for " + meta.label);
	meta.title = talk[0]; meta.point = talk[1]; meta.more = talk[2];
	meta.detail = meta.say + (meta.ask ? " " + meta.ask : ""); // the long version, kept for reference
	meta.ask = talk[3];
	const s = pres.addSlide({ masterName: meta.master || "CONTENT", sectionTitle: currentSection });
	if (!meta.master) {
		s.addText(meta.title, { placeholder: "title" });
		M(s, meta.kicker, MX, 0.38, 8, 0.28, { color: K.acc, fontSize: 12 });
		T(s, meta.point, MX, 1.2, CW, 0.34, { fontSize: 16, valign: "middle" }); // the one point, always here
		if (meta.chip) chip(s, meta.chip[0], meta.chip[1], undefined, undefined, undefined, { dash: meta.chip[1] === K.amber ? "dash" : "solid" });
	}
	if (!meta.backup) meta.seconds = Math.max(15, Math.round(((meta.point + " " + meta.more.join(" ")).split(/\s+/).length / WPM) * 60 / 5) * 5);
	meta.slide = s;
	SCRIPT.push(meta);
	return s;
}
const LIVE = ["running live", K.green];
const MEASURED = ["measured on the real phone", K.green];

// =============================================================================================
// 1. Title
// =============================================================================================
section("The talk");
{
	const s = slide({ master: "TITLE", label: "Title", title: "PhoneFusion",
		say: "This is PhoneFusion. It lets me use an Android phone from a Windows laptop, in a window, with the mouse, keyboard and touchpad. " +
			"I will present it from the operating-system point of view: which processes and threads run, how they talk, how their work is scheduled, and what was measured.",
	});
	M(s, "operating systems  ·  semester project", MX, 1.2, 7, 0.3, { color: K.acc, fontSize: 13 });
	T(s, "PhoneFusion", MX, 1.6, 7.2, 1.2, { fontSize: 66, bold: true });
	T(s, TALK.Title[1], MX, 2.9, 6.6, 1.0, { fontSize: 24 });
	M(s, "presented by", MX, 4.55, 7, 0.25, { color: K.acc, fontSize: 12 });
	T(s, "Muhammad Bilal Khan Lodhi\nMuhammad Abuzar Khakwani\nMuhammad Dawood", MX, 4.85, 7, 1.15, { fontSize: 18, bold: true });
	T(s, "Operating Systems Lab   ·   Semester Project   ·   31 December 2026", MX, 6.2, 7, 0.35, { fontSize: 14, color: K.muted });
	const lx = 8.0, ly = 1.75;
	panel(s, lx, ly, 4.5, 3.0, { r: 0.06 });
	panel(s, lx - 0.25, ly + 3.06, 5.0, 0.14, { fill: K.line, line: K.line, r: 0.5 });
	panel(s, lx + 0.35, ly + 0.3, 1.25, 2.4, { fill: K.panel2, line: K.blue, lw: 1.25, r: 0.05 });
	M(s, "phone", lx + 0.35, ly + 0.36, 1.25, 0.22, { align: "center", fontSize: 9, color: K.blue });
	for (let r = 0; r < 3; r++) for (let c = 0; c < 3; c++) panel(s, lx + 0.5 + c * 0.34, ly + 0.8 + r * 0.42, 0.24, 0.24, { fill: K.line, line: K.line, r: 0.25 });
	panel(s, lx + 1.95, ly + 0.3, 2.2, 1.1, { fill: K.panel2, r: 0.05 });
	M(s, "programs", lx + 2.05, ly + 0.36, 2, 0.22, { fontSize: 9 });
	[1.6, 1.1, 1.9, 0.8].forEach((w, i) => panel(s, lx + 2.05, ly + 0.66 + i * 0.17, w, 0.08, { fill: K.acc, line: K.acc, r: 0.5 }));
	panel(s, lx + 1.95, ly + 1.6, 2.2, 1.1, { fill: K.panel2, r: 0.05 });
	M(s, "who goes next", lx + 2.05, ly + 1.66, 2, 0.22, { fontSize: 9 });
	[[0, 0.7, K.blue], [0.7, 0.25, K.amber], [0.95, 0.4, K.green], [1.35, 0.65, K.blue]].forEach(([dx, w, c]) => panel(s, lx + 2.05 + dx, ly + 2.05, w - 0.03, 0.3, { fill: c, line: c, r: 0.1 }));
	panel(s, 10.2, 5.35, 0.8, 1.5, { line: K.blue, lw: 1.25, r: 0.12 });
	arrow(s, 10.6, 5.35, 10.6, 4.98, { color: K.text, both: true });
	M(s, "USB or Wi-Fi", 10.85, 5.02, 1.6, 0.25, { fontSize: 10.5 });
	M(s, "Android phone", 11.15, 5.95, 1.6, 0.25, { fontSize: 10.5, color: K.blue });
	M(s, "Windows laptop", 8.0, 5.02, 1.8, 0.25, { fontSize: 10.5 });
}

// =============================================================================================
// 2. The problem and the idea
// =============================================================================================
{
	const s = slide({ label: "The problem and the idea", kicker: "the problem and the idea", say: "",
		sources: "README.md and OsTour.Problem (the worded problem statement).",
	});
	const cw = (CW - 0.4) / 2;
	[["Mac + iPhone", "The phone appears in a window. Nothing to set up.", "built in", K.green, "solid"],
		["Windows + Android", "No built-in way that works with every phone.", "missing", K.red, "dash"]].forEach(([k, text, tag, color, dash], i) => {
		const x = MX + i * (cw + 0.4), y = 1.75;
		panel(s, x, y, cw, 2.35, { line: color, dash });
		T(s, k, x + 0.3, y + 0.15, cw - 0.6, 0.4, { fontSize: 20, bold: true });
		laptop(s, x + 1.0, y + 0.78, 1.45);
		phoneShape(s, x + 4.3, y + 0.72, 1.0, { line: K.muted });
		arrow(s, x + 2.75, y + 1.25, x + 4.15, y + 1.25, { color, dash, both: true, w: 2.25 });
		M(s, tag, x + 2.7, y + 0.9, 1.5, 0.24, { align: "center", fontSize: 11, color, bold: true });
		T(s, text, x + 0.3, y + 1.88, cw - 0.6, 0.35, { fontSize: 14, color: K.muted });
	});
	panel(s, MX, 4.4, CW, 2.2, { fill: K.panel2, line: K.acc, lw: 2 });
	T(s, "PhoneFusion", MX + 0.4, 4.6, 4.2, 0.6, { fontSize: 30, bold: true });
	T(s, "puts your Android phone in a window on the laptop", MX + 0.4, 5.3, 4.4, 0.9, { fontSize: 16, color: K.muted });
	M(s, "to do that, it works like a small operating system:", 5.6, 4.62, 6.9, 0.25, { color: K.text });
	[["starts helper programs", 5.6], ["lets them talk", 8.15], ["keeps them running", 10.05]].forEach(([t, x], i) => pill(s, x, 5.05, i === 0 ? 2.4 : i === 1 ? 1.75 : 2.2, 0.44, t, K.acc, { fs: 11.5 }));
	M(s, "the screen picture comes from a free open-source viewer, not changed", 5.6, 5.85, 6.9, 0.25, { fontSize: 10.5 });
}

// =============================================================================================
// 3. What you can do with it
// =============================================================================================
{
	const s = slide({ label: "What you can do", kicker: "what it does", say: "",
		chip: ["tested on one phone, one laptop", K.muted],
		sources: "docs/COMPATIBILITY.md section 1 (tested features); compat/devices.md (touchpad, wireless, lock screen and file-sending sections).",
	});
	const tw = (CW - 0.3) / 2, th = 1.5;
	const icons = [
		(x, y) => { laptop(s, x, y + 0.05, 1.0); panel(s, x + 0.36, y + 0.1, 0.28, 0.5, { fill: K.bg, line: K.blue, lw: 1.25, r: 0.1 }); },
		(x, y) => { [0, 1].forEach((i) => s.addShape(pres.ShapeType.ellipse, { x: x + 0.1 + i * 0.26, y: y + 0.3, w: 0.2, h: 0.2, fill: { color: K.text }, line: { color: K.text, width: 0 } })); arrow(s, x + 0.65, y + 0.4, x + 1.0, y + 0.4, { color: K.text, w: 2 }); },
		(x, y) => { laptop(s, x, y + 0.1, 0.6); phoneShape(s, x + 0.85, y + 0.05, 0.6); arrow(s, x + 0.62, y + 0.3, x + 0.83, y + 0.3, { color: K.text, dash: "dash", head: false, w: 2 }); },
		(x, y) => { [0.7, 0.48, 0.26].forEach((w) => s.addShape(pres.ShapeType.ellipse, { x: x + 0.5 - w / 2, y: y + 0.4 - w / 2, w, h: w, fill: { color: K.bg, transparency: 100 }, line: { color: K.text, width: 1.5 } })); },
		(x, y) => { [0.2, 0.4, 0.6, 0.45, 0.25].forEach((h, i) => s.addShape(pres.ShapeType.rect, { x: x + 0.1 + i * 0.18, y: y + 0.7 - h, w: 0.1, h, fill: { color: K.text }, line: { color: K.text, width: 0 } })); },
		(x, y) => { panel(s, x + 0.05, y + 0.1, 0.42, 0.56, { fill: K.bg, line: K.text, lw: 1.5, r: 0.03 }); arrow(s, x + 0.52, y + 0.38, x + 0.8, y + 0.38, { color: K.text, w: 2 }); phoneShape(s, x + 0.84, y + 0.08, 0.6); },
	];
	[["See the phone's screen", "The phone is in a window on the laptop.", "tested: cable and Wi-Fi"],
		["Click, type and swipe", "Mouse, keyboard, and two-finger swipes like on a phone.", "tested"],
		["No cable after the first time", "It connects over Wi-Fi by itself.", "tested"],
		["Unlock with a fingerprint", "The laptop's fingerprint reader opens the phone.", "tested"],
		["Hear the phone's sound", "The phone's sound plays on the laptop.", "checked by ear"],
		["Send files to the phone", "Drop files on the window. Each file is checked.", "tested: laptop to phone only"]].forEach(([a, b, tag], i) => {
		const x = MX + (i % 2) * (tw + 0.3), y = 1.75 + Math.floor(i / 2) * (th + 0.15);
		panel(s, x, y, tw, th);
		icons[i](x + 0.3, y + 0.35);
		T(s, a, x + 1.75, y + 0.15, tw - 1.95, 0.4, { fontSize: 17, bold: true, valign: "middle" });
		T(s, b, x + 1.75, y + 0.58, tw - 1.95, 0.4, { fontSize: 13, color: K.muted });
		M(s, tag, x + 1.75, y + 1.08, tw - 1.95, 0.25, { fontSize: 10.5, color: K.green });
	});
}

// =============================================================================================
// 4. How it is built
// =============================================================================================
{
	const s = slide({ label: "Architecture", kicker: "architecture: processes and pipes",
		title: "One parent, its child processes, and the phone side they reach",
		chip: LIVE,
		say: "This is the whole system. On the left is the laptop. PhoneFusion is the parent process, with its own threads in violet. It starts five kinds of child process, in teal, all inside one Windows job object: a private ADB server, the mirror, which is scrcpy unmodified, the touch injector's connection, the statistics agent's connection, and one process per file being sent. " +
			"Each child is joined to the parent by anonymous pipes. On the right, in blue, is the phone. The debugging daemon carries everything. scrcpy's server captures the screen. My agent runs as the shell user: it injects touches and reads the kernel's files under /proc. A companion app holds the control link, a socket with heartbeats.",
		sources: "SessionSupervisor.cs, ChildProcess.cs, PhoneSide.cs, PhoneTouch.cs, AdbFileSink.cs; the app's Processes view.",
	});
	const top = 1.6, rowY = [2.38, 3.02, 3.66, 4.3, 4.94], rh = 0.52;
	frame(s, MX, top, 8.0, 5.25);
	M(s, "LAPTOP  ·  Windows 11", MX + 0.2, top + 0.1, 4, 0.25, { color: K.text, fontSize: 11.5, bold: true });
	panel(s, 0.8, 2.1, 2.75, 3.5, { fill: K.panel2, line: K.acc, lw: 1.75 });
	T(s, "PhoneFusion.exe", 0.95, 2.18, 2.5, 0.32, { fontSize: 16, bold: true });
	M(s, "main program (parent process)", 0.95, 2.48, 2.55, 0.22, { color: K.acc, fontSize: 10 });
	M(s, "its workers (threads):", 0.95, 2.7, 2.55, 0.2, { fontSize: 9.5 });
	["watches the mouse", "sends swipes", "picks the next file", "reads each pipe", "waits for each helper"].forEach((t, i) => pill(s, 0.95, 2.96 + i * 0.51, 2.45, 0.4, t, K.thr));
	frame(s, 4.55, 1.98, 3.87, 3.62, { line: K.acc, dash: "dash" });
	M(s, "helper programs, in one box (job object)", 4.7, 2.04, 3.6, 0.25, { color: K.acc, fontSize: 10 });
	const kids = [
		["debug bridge", "the link to the phone", "stdout"],
		["mirror", "open source, not changed", "stdout"],
		["touch", "sends your touches", "stdin+stdout"],
		["agent", "reads the phone's numbers", "stdout"],
		["file", "one helper for each file", "stdin"],
	];
	kids.forEach(([a, b, p], i) => {
		const y = rowY[i];
		panel(s, 4.7, y, 3.57, rh, { line: K.acc, lw: 1.5 });
		T(s, a, 4.82, y, 1.25, rh, { fontSize: 13.5, bold: true, valign: "middle" });
		M(s, b, 6.05, y, 2.2, rh, { valign: "middle", fontSize: 9.5 });
		if (p === "stdin") pipe(s, 3.55, y + rh / 2 + 0.07, 4.7, y + rh / 2 + 0.07);
		else pipe(s, 4.7, y + rh / 2 + 0.07, 3.55, y + rh / 2 + 0.07, { both: p === "stdin+stdout" });
		M(s, { stdout: "to main", stdin: "to helper", "stdin+stdout": "both ways" }[p], 3.55, y + 0.02, 1.0, 0.22, { fontSize: 9.5, align: "center", color: K.text });
	});
	M(s, "USB or\nWi-Fi", 8.62, top + 0.1, 0.76, 0.45, { align: "center", color: K.text, fontSize: 10.5 });
	frame(s, 9.4, top, RIGHT - 9.4, 5.25, { line: K.blue });
	M(s, "PHONE  ·  Android 15", 9.55, top + 0.1, 3, 0.25, { color: K.text, fontSize: 11.5, bold: true });
	const phone = [["debugging service", "the phone's end of the link"], ["screen server", "turns the screen into video"], ["touch helper", "taps the screen for you"],
		["numbers helper", "reads the kernel's files"], ["Download folder", "file checked, then named"]];
	const px = 9.55, pw = RIGHT - 9.4 - 0.3;
	phone.forEach(([a, b], i) => {
		const y = rowY[i];
		phoneBox(s, px, y, pw, rh, a, b, { fs: 12.5, sfs: 10, subMono: true });
		arrow(s, 8.27, y + rh / 2, px, y + rh / 2, { color: K.muted, both: i !== 4, w: 1.25 });
	});
	M(s, "bridge", 8.4, rowY[0] + 0.02, 1.1, 0.2, { align: "center", fontSize: 9 });
	phoneBox(s, px, 5.68, pw, rh, "companion app", "keeps the link open", { fs: 12.5, sfs: 10, subMono: true });
	panel(s, px, 6.32, pw, 0.36, { fill: K.panel2, line: K.blue });
	M(s, "Linux kernel: the core of the phone", px, 6.32, pw, 0.36, { align: "center", valign: "middle", fontSize: 10, color: K.text });
	sock(s, 2.17, 5.94, 2.17, 5.6);
	sock(s, 2.17, 5.94, px, 5.94);
	M(s, "network link (socket): an \"I am alive\" message every 2 s (heartbeat)", 2.35, 6.02, 6.2, 0.22, { color: K.text, fontSize: 10 });
	M(s, "white arrows: tubes for data (pipes).  grey lines: carried by the debug bridge.", 0.8, 6.48, 7.6, 0.22, { fontSize: 10 });
}

// =============================================================================================
// 5. How the phone connects
// =============================================================================================
{
	const s = slide({ label: "How the phone connects", kicker: "the wireless link", say: "",
		chip: MEASURED,
		sources: "WirelessLink.cs (the four steps and the limit). compat/devices.md: 'Wireless' (84 ms median over Wi-Fi, n = 30; cable 75 ms); 'Direct link through the phone's hotspot' ('Cable pulled out mid-session ... session continued after about 1 s').",
	});
	const steps = [["Plug in once", "USB cable, the first time only"], ["The phone says yes", "it is asked to accept Wi-Fi connections"], ["The laptop remembers", "the phone's address is saved"], ["Later: no cable", "it connects over Wi-Fi by itself"]];
	const sw = (CW - 0.9) / 4;
	steps.forEach(([a, b], i) => {
		const x = MX + i * (sw + 0.3);
		panel(s, x, 1.75, sw, 1.75, i === 3 ? { line: K.green, lw: 1.5 } : {});
		step(s, i + 1, x + 0.2, 1.93, 0.38);
		T(s, a, x + 0.72, 1.9, sw - 0.85, 0.44, { fontSize: 15.5, bold: true, valign: "middle" });
		T(s, b, x + 0.2, 2.55, sw - 0.4, 0.8, { fontSize: 13, color: K.muted });
		if (i < 3) arrow(s, x + sw, 2.62, x + sw + 0.3, 2.62);
	});
	s.addShape(pres.ShapeType.roundRect, { x: MX, y: 4.05, w: 3.3, h: 0.6, rectRadius: 0.1, fill: { color: K.blue }, line: { color: K.blue, width: 0 } });
	T(s, "Find phone on Wi-Fi", MX, 4.05, 3.3, 0.6, { fontSize: 16, bold: true, color: K.bg, align: "center", valign: "middle" });
	M(s, "the button that looks for the phone", MX, 4.75, 3.6, 0.25, { fontSize: 10.5, color: K.text });
	big(s, "75 ms", "a touch shows on screen, by cable", 4.6, 3.85, 2.6, { size: 40, gap: 0.8, lfs: 13, lh: 0.5 });
	big(s, "84 ms", "the same touch, over Wi-Fi", 7.4, 3.85, 2.4, { size: 40, gap: 0.8, lfs: 13, lh: 0.5 });
	big(s, "about 1 s", "to carry on after the cable is pulled out", 10.0, 3.85, 2.7, { size: 40, gap: 0.8, lfs: 13, lh: 0.5 });
	panel(s, MX, 5.95, CW, 0.52, { line: K.red });
	M(s, "limit", MX + 0.2, 5.95, 0.9, 0.52, { color: K.red, valign: "middle", fontSize: 12 });
	T(s, "After the phone restarts, the cable is needed once again.", MX + 1.15, 5.95, CW - 1.3, 0.52, { fontSize: 14, valign: "middle" });
}

// =============================================================================================
// 6. One swipe
// =============================================================================================
{
	const s = slide({ label: "One swipe", kicker: "how a touch reaches the phone", say: "",
		chip: MEASURED,
		sources: "compat/devices.md: 'Two-finger touchpad swipe' (touch to visible change median 75 ms, p95 83 ms, n = 30); 'Wireless' (84 ms median, n = 30). TouchpadSwipe.cs, PhoneTouch.cs for the path.",
	});
	const lw = 7.4, px0 = 8.6, pw = RIGHT - px0;
	frame(s, MX, 1.7, lw, 3.55);
	M(s, "LAPTOP", MX + 0.15, 1.77, 2, 0.22, { color: K.text, bold: true });
	frame(s, px0, 1.7, pw, 3.55, { line: K.blue });
	M(s, "PHONE", px0 + 0.15, 1.77, 2, 0.22, { color: K.text, bold: true });
	M(s, "USB or\nWi-Fi", MX + lw, 3.25, px0 - MX - lw, 0.5, { align: "center", fontSize: 10.5 });
	const y1 = 2.2, bh = 1.1, y2 = 3.85;
	node(s, MX + 0.25, y1, 1.9, bh, "touchpad", "you swipe with two fingers", { fs: 14, sfs: 11 });
	thread(s, MX + 2.75, y1, 2.0, bh, "PhoneFusion", "a worker (thread) reads the swipe", { fs: 14, sfs: 11 });
	proc(s, MX + 5.35, y1, 1.8, bh, "touch helper", "sends it on", { fs: 14, sfs: 11 });
	phoneBox(s, px0 + 0.3, y1, pw - 0.6, bh, "the phone", "a helper taps the screen", { fs: 14, sfs: 11 });
	phoneBox(s, px0 + 0.3, y2, pw - 0.6, bh, "the screen changes", "and is sent back as video", { fs: 14, sfs: 11 });
	proc(s, MX + 2.75, y2, 4.4, bh, "mirror helper", "shows the new picture in the window", { fs: 14, sfs: 11 });
	[[MX + 0.25, y1], [MX + 2.75, y1], [px0 + 0.3, y1], [px0 + 0.3, y2], [MX + 2.75, y2]].forEach(([x, y], i) => step(s, i + 1, x - 0.1, y - 0.13, 0.32));
	arrow(s, MX + 2.15, y1 + bh / 2, MX + 2.75, y1 + bh / 2);
	pipe(s, MX + 4.75, y1 + bh / 2, MX + 5.35, y1 + bh / 2);
	M(s, "pipe", MX + 4.7, y1 + 0.22, 0.7, 0.2, { align: "center", fontSize: 9.5, color: K.text });
	arrow(s, MX + 7.15, y1 + bh / 2, px0 + 0.3, y1 + bh / 2);
	arrow(s, px0 + pw / 2, y1 + bh, px0 + pw / 2, y2);
	sock(s, px0 + 0.3, y2 + bh / 2, MX + 7.15, y2 + bh / 2);
	big(s, "75 ms", "from the swipe to the new picture, by cable", MX, 5.4, 5.0, { size: 44, gap: 0.85, lfs: 13, lh: 0.3 });
	big(s, "84 ms", "the same over Wi-Fi", 6.2, 5.4, 4.0, { size: 44, gap: 0.85, lfs: 13, lh: 0.3 });
}

// =============================================================================================
// 7. Phone-like swipes
// =============================================================================================
{
	const s = slide({ label: "Phone-like swipes", kicker: "two-finger swipes", say: "",
		chip: MEASURED,
		sources: "compat/devices.md: 'Two-finger touchpad swipe' (finger events for 35-90 ms, then Windows' glide for up to 0.8 s, adding 5-10 times the finger movement; 'one page per flick, 6 of 6') and 'Up and down swipes after the glide was removed' ('14 strokes, 14 as expected'; 'Not tested: the user's own fingers with this scaling'). TouchpadSwipe.cs.",
	});
	const row = (y, tag, color, dash, glideW, glideText, result, resColor) => {
		panel(s, MX, y, CW, 1.85, { line: color, dash });
		M(s, tag, MX + 0.25, y + 0.12, 2, 0.25, { color, fontSize: 12, bold: true });
		const bx = MX + 0.3, by = y + 0.75;
		s.addShape(pres.ShapeType.rect, { x: bx, y: by, w: 0.9, h: 0.4, fill: { color: K.green }, line: { color: K.green, width: 0 } });
		M(s, "your fingers move", bx - 0.05, by + 0.5, 1.9, 0.22, { fontSize: 10.5, color: K.text });
		s.addShape(pres.ShapeType.rect, { x: bx + 0.95, y: by, w: glideW, h: 0.4, fill: { color: color === K.red ? K.red : K.bg }, line: { color, width: 1.25, dashType: color === K.red ? "solid" : "dash" } });
		T(s, glideText, bx + 0.95, by, glideW, 0.4, { fontSize: 12.5, color: color === K.red ? K.bg : K.muted, align: "center", valign: "middle", bold: color === K.red });
		arrow(s, bx + glideW + 1.05, by + 0.2, bx + glideW + 1.55, by + 0.2);
		T(s, result, bx + glideW + 1.7, y + 0.35, CW - glideW - 2.3, 1.2, { fontSize: 17, bold: true, color: resColor, valign: "middle" });
	};
	row(1.75, "before", K.red, "solid", 5.6, "the touchpad keeps gliding, for up to 0.8 s", "The phone moved too far.\nPages were skipped.", K.red);
	row(3.8, "after", K.green, "solid", 1.9, "finger lifted", "One swipe moves one page.\n6 of 6 in the test.", K.green);
	panel(s, MX, 5.95, CW, 0.52);
	T(s, "Checked by replaying recorded swipes on the real phone. Not yet checked by hand with this version.", MX + 0.25, 5.95, CW - 0.5, 0.52, { fontSize: 13.5, valign: "middle", color: K.muted });
}

// =============================================================================================
// 8. Fingerprint unlock
// =============================================================================================
{
	const s = slide({ label: "Fingerprint unlock", kicker: "unlocking the phone", say: "",
		chip: MEASURED,
		sources: "compat/devices.md 'Lock screen: black picture and slow unlock' ('fingerprint accepted to PIN typed 0.5 s, unlocked confirmed 1.5 s after the fingerprint'; the first two quick attempts did not open the phone and fell back to the old path; the PIN pad shows black). PinVault.cs, PhoneLock.cs.",
	});
	const steps = [["Finger on the laptop", "the laptop checks it", false], ["The saved PIN is unlocked", "it is kept locked on the laptop", false], ["PhoneFusion types the PIN", "on the phone's lock screen", true], ["The phone opens", "", true]];
	const sw = (CW - 0.9) / 4;
	steps.forEach(([a, b, onPhone], i) => {
		const x = MX + i * (sw + 0.3);
		(onPhone ? phoneBox : node)(s, x, 1.95, sw, 1.4, a, b, { fs: 15, sfs: 12 });
		step(s, i + 1, x - 0.1, 1.82, 0.34);
		if (i < 3) arrow(s, x + sw, 2.65, x + sw + 0.3, 2.65);
	});
	M(s, "on the laptop", MX, 3.45, 2 * sw + 0.3, 0.22, { align: "center", color: K.text });
	M(s, "on the phone", MX + 2 * (sw + 0.3), 3.45, 2 * sw + 0.3, 0.22, { align: "center", color: K.blue });
	big(s, "1.5 s", "from your finger to the open phone, in one real use", MX, 4.0, 5.0, { size: 54, gap: 1.0, lfs: 14, lh: 0.5 });
	panel(s, 6.3, 4.1, RIGHT - 6.3, 1.5);
	T(s, "The phone's own fingerprint cannot be sent.", 6.55, 4.2, RIGHT - 6.8, 0.5, { fontSize: 16, bold: true, valign: "middle" });
	T(s, "A fingerprint never leaves its device. So the laptop checks your finger, and PhoneFusion types the PIN.", 6.55, 4.72, RIGHT - 6.8, 0.8, { fontSize: 13, color: K.muted });
}

// =============================================================================================
// 9. It keeps itself running
// =============================================================================================
{
	const s = slide({ label: "Keeps itself running", kicker: "process management", say: "",
		chip: MEASURED,
		sources: "compat/devices.md, 31 December ('exit code 1 collected at 169 ms, delay 250 ms chosen, new process running at 427 ms'); 29 December ('1.5 to 2.3 s over three kills'; 'No engine or ADB process left behind'). RestartPolicy.cs. Screenshot: the app's Processes view of that session.",
	});
	const st = ["running", "it stops", "end number read", "short wait", "started again"];
	const pw = 2.1, pg = (CW - 5 * pw) / 4;
	st.forEach((t, i) => {
		const x = MX + i * (pw + pg);
		pill(s, x, 1.8, pw, 0.44, t, i === 1 ? K.red : i === 4 ? K.green : K.line, { fs: 12, body: true });
		if (i < 4) arrow(s, x + pw, 2.02, x + pw + pg, 2.02);
	});
	M(s, "the app's own record: we stopped the mirror helper on purpose", MX, 2.5, 8, 0.22, { fontSize: 10.5 });
	const res = annotate(s, "recovery", { x: MX, y: 2.78, w: 7.3, h: 2.5 }, "The app's record: time since the stop and what happened at each moment");
	big(s, "427 ms", "from the stop to a new running helper", 8.2, 2.5, 4.5, { size: 44, gap: 0.82, lh: 0.3 });
	key(s, res, 8.2, 3.75, 4.5, { rowH: 0.39 });
	M(s, "operating-system ideas used here", MX, 5.72, 6, 0.22, { color: K.text });
	let px = MX;
	[["programs and helpers (processes)", 3.3], ["tubes for data (pipes)", 2.4], ["workers (threads)", 2.0], ["starting again after a stop", 2.9]].forEach(([t, w]) => { pill(s, px, 6.05, w, 0.42, t, K.acc, { fs: 11 }); px += w + 0.15; });
}

// =============================================================================================
// 10. Results, limits, demo
// =============================================================================================
{
	const s = slide({ label: "Results, limits, demo", kicker: "results and demo", say: "",
		chip: ["one phone, one laptop", K.muted],
		sources: "compat/devices.md: touchpad section (75 ms median, n = 30); 'Wireless' (84 ms); lock-screen section (1.5 s); 31 December (427 ms); 29 December ('Open phone to first frame: About 1.2 s on an idle machine'). docs/COMPATIBILITY.md sections 1 and 3.",
	});
	const tiles = [["75 ms", "from a touch to the change on screen (84 ms on Wi-Fi)"], ["1.2 s", "about, from \"open phone\" to the first picture"], ["1.5 s", "from fingerprint to open phone"], ["427 ms", "from a stopped helper to a new one"]];
	const tw = (CW - 0.6) / 4;
	tiles.forEach(([v, a], i) => {
		const x = MX + i * (tw + 0.2);
		panel(s, x, 1.72, tw, 1.5);
		T(s, v, x + 0.22, 1.8, tw - 0.4, 0.75, { fontSize: 38, bold: true, color: K.green });
		T(s, a, x + 0.22, 2.62, tw - 0.4, 0.5, { fontSize: 12.5, color: K.muted });
	});
	panel(s, MX, 3.42, CW, 0.52, { line: K.red });
	M(s, "limits", MX + 0.2, 3.42, 0.9, 0.52, { color: K.red, valign: "middle", fontSize: 12 });
	T(s, "Tested on one phone and one laptop.   USB debugging must be switched on once.   Calls are not finished.", MX + 1.15, 3.42, CW - 1.3, 0.52, { fontSize: 13.5, valign: "middle" });
	M(s, "live demo", MX, 4.15, 4, 0.22, { color: K.text });
	const steps = ["Open the phone", "Click and type", "Swipe between home pages", "Unlock with the fingerprint", "Pull the cable out, carry on", "Send a file"];
	const sw = (CW - 1.0) / 6;
	steps.forEach((a, i) => {
		const x = MX + i * (sw + 0.2), y = 4.5;
		panel(s, x, y, sw, 2.0);
		step(s, i + 1, x + 0.2, y + 0.2, 0.38);
		T(s, a, x + 0.2, y + 0.78, sw - 0.35, 1.05, { fontSize: 14.5, bold: true });
		if (i < 5) arrow(s, x + sw, y + 1.0, x + sw + 0.2, y + 1.0);
	});
}

// =============================================================================================
// Backup slides
// =============================================================================================
section("Backup");
{
	const s = slide({ backup: true, label: "Backup: the operating-system side", kicker: "backup  ·  for questions", say: "",
		sources: "OsCatalogue.cs; compat/devices.md file-sending section (scheduling run A: average wait 1.26 s; 'at most 21 of the 29 pool blocks'; '120 MB ... working set stayed at about 200 MB'); 31 December (427 ms).",
	});
	const rows = [
		["Programs and helpers", "processes", "One main program starts five helpers and watches them."],
		["Tubes for data", "pipes", "Each helper talks to the main program through pipes."],
		["Workers", "threads", "Workers inside the main program read pipes and send swipes."],
		["Starting again", "process management", "A stopped helper was running again in 427 ms."],
		["Who goes next", "scheduling", "Files to the phone take turns. A small file can go first."],
		["Locks in one order", "no deadlock", "Locks are always taken in the same order, so nothing gets stuck."],
		["Fixed memory boxes", "buffer pool", "29 boxes of the same size are used again and again."],
		["Live monitor", "a page in the app", "It shows the helpers, pipes and files while the app runs."],
	];
	const cw = (CW - 0.3) / 2;
	rows.forEach(([a, term, t], i) => {
		const x = MX + Math.floor(i / 4) * (cw + 0.3), y = 1.75 + (i % 4) * 1.2;
		panel(s, x, y, cw, 1.05);
		T(s, [{ text: a, options: { bold: true } }, { text: "   (" + term + ")", options: { fontFace: MONO, fontSize: 10.5, color: K.acc } }], x + 0.25, y + 0.1, cw - 0.5, 0.4, { fontSize: 15.5, valign: "middle" });
		T(s, t, x + 0.25, y + 0.52, cw - 0.5, 0.45, { fontSize: 12.5, color: K.muted });
	});
}
{
	const s = slide({ backup: true, label: "Backup: built on", kicker: "backup  ·  credits",
		say: "PhoneFusion does not contain its own screen-mirroring code. The picture, the sound and the basic mouse and keyboard input come from scrcpy 5.2 by Genymobile, under the Apache License 2.0. It is shipped exactly as released, together with the Android Debug Bridge, FFmpeg and SDL that come in its release, and PhoneFusion starts and supervises it as a child process. It is not modified or reimplemented. The laptop app is written on .NET 10, the phone-side code in Kotlin, and the messages use Protocol Buffers. The licence texts ship with the package. On the gap: Microsoft's Phone Link mirrors the screen only on selected phone models, and scrcpy mirrors any phone but is a bare command-line viewer; mirroring Android on Windows is possible, what was missing is the layer around it.",
		sources: "README.md, 'Third-party software'; packaging/ for the licence texts; OsTour.Problem for the wording of the gap.",
	});
	M(s, "used as released, not modified", MX, 1.75, 6, 0.22, { color: K.text });
	[["scrcpy 5.2", "Genymobile, Apache License 2.0", "the screen picture, sound, basic mouse and keyboard input"],
		["Android Debug Bridge, FFmpeg, SDL", "as shipped inside the scrcpy release", "the debug bridge, video decoding, the window"],
		[".NET 10, Kotlin, Protocol Buffers", "platform and libraries", "the laptop app, the phone-side code, the message format"]].forEach(([a, b, t], i) => {
		const y = 2.1 + i * 0.95;
		panel(s, MX, y, CW, 0.82);
		T(s, a, MX + 0.3, y + 0.08, 4.6, 0.36, { fontSize: 16, bold: true });
		M(s, b, MX + 0.3, y + 0.46, 4.6, 0.25, { fontSize: 10.5 });
		T(s, t, MX + 5.2, y, CW - 5.5, 0.82, { fontSize: 14, color: K.muted, valign: "middle" });
	});
	M(s, "written for this project", MX, 5.1, 6, 0.22, { color: K.acc });
	let px = MX;
	[["supervisor", 1.3], ["pipes and control link", 2.3], ["file scheduler", 1.6], ["bounded buffers", 1.7], ["buffer pool", 1.3], ["lock manager", 1.45], ["phone agent", 1.35]].forEach(([t, w]) => { pill(s, px, 5.45, w, 0.4, t, K.acc, { fs: 11 }); px += w + 0.1; });
	px = MX;
	[["touchpad swipes", 1.75], ["wireless set-up", 1.7], ["fingerprint unlock", 1.95], ["live monitor", 1.4]].forEach(([t, w]) => { pill(s, px, 5.98, w, 0.4, t, K.acc, { fs: 11 }); px += w + 0.1; });
}

// ---------------------------------------------------------------------------------------------
// Notes, theme, speaker script
// ---------------------------------------------------------------------------------------------
SCRIPT.forEach((m) => {
	const ph = m.placeholder ? "PLACEHOLDER ON THIS SLIDE: the screenshot is not in assets/app/ yet, or screenshots.json has not marked it reviewed and given it callouts.\n\n" : "";
	m.slide.addNotes(ph + "Point: " + m.point + (m.more.length ? "\n\nAlso say: " + m.more.join(" ") : "") + "\n\nIf asked: " + m.ask + (m.detail ? "\n\nMore detail: " + m.detail : "") + (m.sources ? "\n\nSources: " + m.sources : ""));
});

async function applyTheme(file) {
	const JSZip = require(require.resolve("jszip", { paths: [require.resolve("pptxgenjs")] }));
	const zip = await JSZip.loadAsync(fs.readFileSync(file));
	const part = "ppt/theme/theme1.xml";
	const slots = ["dk1", "lt1", "dk2", "lt2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink"];
	const scheme = `<a:clrScheme name="${THEME.name}">` + slots.map((k) => `<a:${k}><a:srgbClr val="${THEME.colors[k]}"/></a:${k}>`).join("") + "</a:clrScheme>";
	const xml = (await zip.file(part).async("string"))
		.replace(/<a:clrScheme\b[\s\S]*?<\/a:clrScheme>/, () => scheme)
		.replace(/(<a:(?:theme|fontScheme)\b[^>]*?\bname=")[^"]*"/g, (_, head) => `${head}${THEME.name}"`);
	zip.file(part, xml);
	Object.keys(zip.files).filter((n) => zip.files[n].dir).forEach((n) => { delete zip.files[n]; }); // folder entries upset some viewers
	fs.writeFileSync(file, await zip.generateAsync({ type: "nodebuffer", compression: "DEFLATE" }));
}

function writeScript() {
	const main = SCRIPT.filter((m) => !m.backup);
	const total = main.reduce((a, m) => a + m.seconds, 0);
	const mmss = (t) => `${Math.floor(t / 60)}:${String(t % 60).padStart(2, "0")}`;
	let out = "# PhoneFusion: speaker script\n\n";
	out += `Generated by build-deck.js; edit the text there, not here. ${main.length} slides, ${mmss(total)} at the timings below (${WPM} words a minute), then ${SCRIPT.length - main.length} backup slides for questions.\n\n`;
	out += "Each slide carries one point under its title. Reading the points in order, and pointing at the pictures, is the talk. The bullets are the most that needs adding. \"If asked\" holds the detail and the named credits; \"Sources\" says where every figure comes from. The times below count only the words: allow about as much again for pointing at the pictures, and the live demonstration on top.\n\n";
	out += "## The points, in order\n\n";
	SCRIPT.forEach((m, i) => { out += `${i + 1}. ${m.point}\n`; });
	out += "\n";
	out += "| # | Slide | Time | Running total |\n|---|---|---|---|\n";
	let run = 0;
	SCRIPT.forEach((m, i) => { if (!m.backup) run += m.seconds; out += `| ${i + 1} | ${m.label}${m.placeholder ? " (placeholder)" : ""} | ${m.backup ? "questions only" : m.seconds + " s"} | ${m.backup ? "" : mmss(run)} |\n`; });
	out += "\n";
	SCRIPT.forEach((m, i) => {
		out += `## ${i + 1}. ${m.label}${m.backup ? " (backup)" : ` (${m.seconds} s)`}\n\n`;
		out += `Title: ${m.title}\n\n`;
		if (m.placeholder) out += "**This slide still carries a placeholder: its screenshot is not usable yet (see screenshots.json).**\n\n";
		out += `**Point (on the slide):** ${m.point}\n\n`;
		m.more.forEach((l) => { out += `- ${l}\n`; });
		if (m.more.length) out += "\n";
		out += `If asked (easy answers): ${m.ask}\n\n`;
		if (m.detail) out += `More detail, for you only: ${m.detail}\n\n`;
		if (m.sources) out += `Sources: ${m.sources}\n\n`;
	});
	out += "## Word list\n\n| Word | Plain meaning |\n|---|---|\n";
	WORDS.forEach(([w, m]) => { out += `| ${w} | ${m} |\n`; });
	fs.writeFileSync(SCRIPT_OUT, out, "utf8");
	return mmss(total);
}

(async () => {
	await pres.writeFile({ fileName: OUT });
	await applyTheme(OUT);
	const t = writeScript();
	console.log("wrote", OUT);
	console.log("wrote", SCRIPT_OUT, "talk length", t);
	if (PENDING.length) console.log("placeholders still in the deck:", [...new Set(PENDING.map((p) => p.file))].join(", "));
})().catch((e) => { console.error(e); process.exit(1); });
