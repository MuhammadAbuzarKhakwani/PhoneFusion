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
const OUT = path.join(HERE, "PhoneFusion-OS-presentation.pptx");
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
	box(K.acc, "process", 0.6); box(K.thr, "thread", 0.52); box(K.blue, "phone side", 0.85);
	ln("solid", "pipe", 0.36); ln("dash", "socket", 0.52);
	tag(K.green, "measured / live", 1.25); tag(K.amber, "demo / simulated", 1.35);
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
	"Title": ["PhoneFusion", "Use an Android phone from a Windows laptop, explained as an operating system.",
		["I will show which processes and threads run, how they talk, and what was measured."]],
	"The gap": ["The gap", "A Mac shows an iPhone in a window; PhoneFusion adds the missing layer for Android on Windows.",
		["Windows has nothing built in that works with any Android phone.", "The screen picture comes from an open-source viewer, used unmodified.", "Everything in the top row is what I built."]],
	"One window": ["One window on the desktop", "Everything is reached from one window: the phone, sending files, and a live monitor.",
		["Point at the five pages on the left.", "The phone's screen opens in its own window."]],
	"The main idea": ["The main idea", "A phone session is many processes and threads, and PhoneFusion manages them like an operating system.",
		["It does six things an operating system does.", "The rest of the talk takes them in this order."]],
	"Architecture": ["Architecture", "One parent process starts five kinds of child process and reaches the phone through them.",
		["Teal boxes are processes, violet are threads, blue is the phone.", "Solid arrows are pipes; the dashed one is a socket."]],
	"Process management": ["Process management", "Every child is created, watched, and restarted if it dies.",
		["Follow the six numbered states.", "Below is the app's own record: a new process 427 milliseconds after the kill."]],
	"Inter-process communication": ["Inter-process communication", "The parent talks to each child through pipes, and a heartbeat tells it when the phone goes quiet.",
		["Each pipe has its own reader thread.", "Six seconds of silence closes the link, then it tries again."]],
	"A finding about pipes": ["A finding about pipes", "On Windows the debug bridge changed raw bytes, so sound now travels as text.",
		["Input stopped at one particular byte; output gained extra bytes.", "A loop test found it: 320,000 samples out, 322,156 back."]],
	"Threads and synchronisation": ["Threads and synchronisation", "Two threads share work through a buffer; when the buffer is full, the producer waits.",
		["On top, the touchpad queue is allowed to grow.", "Below, the live view shows a reader blocked on a full buffer."]],
	"CPU scheduling": ["CPU scheduling", "Each file is a process on the link, and a small file overtakes a large one.",
		["Follow callouts one to four on the chart.", "Waiting, turnaround and response time are measured for every file."]],
	"Choosing a policy": ["Choosing a policy", "The same files are replayed under seven policies: round robin answers first, but everyone waits longer.",
		["The green bar is measured; the amber bars are simulated.", "The rule: lowest average wait, then fewest switches."]],
	"Deadlock": ["Deadlock", "Locks are always taken in the same order, so deadlock cannot happen; the demonstration shows the alternative.",
		["Left: the rule in the product, with nothing refused and no cycle found.", "Right: steps one to five of a deadlock that is found and broken."]],
	"Memory management": ["Memory management", "A fixed pool of equal buffers keeps memory flat, whatever the size of the file.",
		["At most 21 of the 29 buffers were ever in use.", "Sending a 120 megabyte file did not change the memory in use."]],
	"Protection and the kernel interface": ["Protection", "The phone's kernel decides what our agent may read: some files are allowed, some are refused.",
		["The agent runs as the shell user, not as an installed app.", "Where the kernel refuses, the monitor says so and shows no zero."]],
	"One swipe, end to end": ["One swipe, end to end", "One swipe passes through thirteen steps and shows on screen about 75 milliseconds later.",
		["Steps one to seven carry the touch to the phone.", "Steps eight to thirteen bring the picture back."]],
	"Measured results": ["Measured results", "These numbers were measured on the real phone, each with its condition.",
		["One phone and one laptop; nothing else has been tested."]],
	"The whole system in one window": ["The OS monitor", "The monitor shows the whole system live, and every panel is one idea from this talk.",
		["Point at the eight numbered panels.", "The figures are those of the moment the picture was taken."]],
	"Close-up: the system map": ["Close-up: the system map", "The running app draws its own architecture: every process, pipe and socket.",
		["It is the same picture as the architecture slide, with live numbers."]],
	"Close-up: queue, buffers, pool, locks": ["Close-up: the file path", "Here are the file queue, the buffers, the memory pool and the two locks, all live.",
		["Each panel is one of the mechanisms from the middle of the talk."]],
	"Limits and what comes next": ["Limits and next steps", "It is tested on one phone and one laptop, and these are its limits.",
		["Calls through the laptop are unfinished and switched off.", "Next comes a second phone and files in the other direction."]],
	"Demonstration and close": ["Live demonstration", "Now six things happen on screen, one for each operating-system idea.",
		["A phone session, run as a small operating system. Thank you."]],
	"Backup: compatibility": ["Compatibility", "It is tested on one phone and one laptop; the rest is expected, not proven.", []],
	"Backup: the wireless link": ["The wireless link", "After one cable connection, the session moves to Wi-Fi by itself.", []],
	"Backup: fingerprint unlock": ["Fingerprint unlock", "The laptop's fingerprint reader releases the saved PIN, and PhoneFusion types it on the phone.", []],
	"Backup: tests and topics not used": ["Checks, and topics not used", "Automated tests check the claims, and the topics not used are listed openly.", []],
	"Backup: built on": ["Built on", "The screen picture comes from open-source software, used unmodified; the rest was written for this project.", []],
};
const SCRIPT = [];
const WPM = 145; // speaking rate the timings assume
let currentSection = null;
function section(title) { pres.addSection({ title }); currentSection = title; }
function slide(meta) {
	const talk = TALK[meta.label];
	if (!talk) throw new Error("no TALK entry for " + meta.label);
	meta.title = talk[0]; meta.point = talk[1]; meta.more = talk[2];
	meta.ask = meta.say + (meta.ask ? " " + meta.ask : "");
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
const LIVE = ["live in the running app", K.green];
const MEASURED = ["measured on the phone", K.green];

// =============================================================================================
// 1. Title
// =============================================================================================
section("Opening");
{
	const s = slide({ master: "TITLE", label: "Title", title: "PhoneFusion",
		say: "This is PhoneFusion. It lets me use an Android phone from a Windows laptop, in a window, with the mouse, keyboard and touchpad. " +
			"I will present it from the operating-system point of view: which processes and threads run, how they talk, how their work is scheduled, and what was measured.",
	});
	M(s, "operating systems  ·  semester project", MX, 1.55, 7, 0.3, { color: K.acc, fontSize: 13 });
	T(s, "PhoneFusion", MX, 2.0, 7.2, 1.2, { fontSize: 66, bold: true });
	T(s, TALK.Title[1], MX, 3.3, 6.6, 1.0, { fontSize: 24 });
	T(s, "[Presenter name]   ·   [Course and section]   ·   [Date]", MX, 5.05, 7, 0.4, { fontSize: 16, color: K.muted });
	M(s, "edit the line above before presenting", MX, 5.5, 7, 0.3, { fontSize: 10.5 });
	const lx = 8.0, ly = 1.75;
	panel(s, lx, ly, 4.5, 3.0, { r: 0.06 });
	panel(s, lx - 0.25, ly + 3.06, 5.0, 0.14, { fill: K.line, line: K.line, r: 0.5 });
	panel(s, lx + 0.35, ly + 0.3, 1.25, 2.4, { fill: K.panel2, line: K.blue, lw: 1.25, r: 0.05 });
	M(s, "phone", lx + 0.35, ly + 0.36, 1.25, 0.22, { align: "center", fontSize: 9, color: K.blue });
	for (let r = 0; r < 3; r++) for (let c = 0; c < 3; c++) panel(s, lx + 0.5 + c * 0.34, ly + 0.8 + r * 0.42, 0.24, 0.24, { fill: K.line, line: K.line, r: 0.25 });
	panel(s, lx + 1.95, ly + 0.3, 2.2, 1.1, { fill: K.panel2, r: 0.05 });
	M(s, "processes", lx + 2.05, ly + 0.36, 2, 0.22, { fontSize: 9 });
	[1.6, 1.1, 1.9, 0.8].forEach((w, i) => panel(s, lx + 2.05, ly + 0.66 + i * 0.17, w, 0.08, { fill: K.acc, line: K.acc, r: 0.5 }));
	panel(s, lx + 1.95, ly + 1.6, 2.2, 1.1, { fill: K.panel2, r: 0.05 });
	M(s, "scheduling", lx + 2.05, ly + 1.66, 2, 0.22, { fontSize: 9 });
	[[0, 0.7, K.blue], [0.7, 0.25, K.amber], [0.95, 0.4, K.green], [1.35, 0.65, K.blue]].forEach(([dx, w, c]) => panel(s, lx + 2.05 + dx, ly + 2.05, w - 0.03, 0.3, { fill: c, line: c, r: 0.1 }));
	panel(s, 10.2, 5.35, 0.8, 1.5, { line: K.blue, lw: 1.25, r: 0.12 });
	arrow(s, 10.6, 5.35, 10.6, 4.98, { color: K.text, both: true });
	M(s, "USB or Wi-Fi", 10.85, 5.02, 1.6, 0.25, { fontSize: 10.5 });
	M(s, "Android phone", 11.15, 5.95, 1.6, 0.25, { fontSize: 10.5, color: K.blue });
	M(s, "Windows laptop", 8.0, 5.02, 1.8, 0.25, { fontSize: 10.5 });
}

// =============================================================================================
// 2. The gap
// =============================================================================================
{
	const s = slide({ label: "The gap", kicker: "the problem",
		say: "On a Mac, your iPhone appears in a window with nothing to set up. For Android and Windows there is no built-in equivalent that works with any phone on any PC. " +
			"Microsoft's Phone Link mirrors the screen only on selected phone models. The open tool scrcpy mirrors any phone, but it is a bare command-line viewer. " +
			"So mirroring is possible. What is missing is the layer around it. I use scrcpy unmodified for the picture, and build that layer on top.",
		sources: "README.md and OsTour.Problem (the worded problem statement).",
	});
	const cw = (CW - 0.4) / 2;
	[["Mac + iPhone", "The phone appears in a window. Nothing to set up.", "built in", K.green, "solid"],
		["Windows + Android", "Nothing built in that works with any phone.", "missing", K.red, "dash"]].forEach(([k, text, tag, color, dash], i) => {
		const x = MX + i * (cw + 0.4), y = 1.75;
		panel(s, x, y, cw, 2.35, { line: color, dash });
		T(s, k, x + 0.3, y + 0.15, cw - 0.6, 0.4, { fontSize: 20, bold: true });
		laptop(s, x + 1.0, y + 0.78, 1.45);
		phoneShape(s, x + 4.3, y + 0.72, 1.0, { line: K.muted });
		arrow(s, x + 2.75, y + 1.25, x + 4.15, y + 1.25, { color, dash, both: true, w: 2.25 });
		M(s, tag, x + 2.7, y + 0.9, 1.5, 0.24, { align: "center", fontSize: 11, color, bold: true });
		T(s, text, x + 0.3, y + 1.88, cw - 0.6, 0.35, { fontSize: 14, color: K.muted });
	});
	M(s, "what PhoneFusion adds, and what it is built on", MX, 4.32, 7, 0.22, { fontSize: 11 });
	panel(s, MX, 4.6, CW, 0.95, { fill: K.panel2, line: K.acc, lw: 1.5 });
	T(s, "PhoneFusion's layer", MX + 0.25, 4.6, 2.9, 0.95, { fontSize: 17, bold: true, valign: "middle" });
	let px = 3.75;
	[["supervision", 1.25], ["wireless set-up", 1.5], ["fingerprint unlock", 1.65], ["touchpad swipes", 1.5], ["file queue", 1.1], ["live monitor", 1.25]].forEach(([t, w]) => { pill(s, px, 4.9, w, 0.36, t, K.acc); px += w + 0.08; });
	panel(s, MX, 5.67, CW, 0.8);
	T(s, "Open-source screen viewer", MX + 0.25, 5.67, 3.2, 0.8, { fontSize: 17, bold: true, valign: "middle", color: K.muted });
	px = 3.9;
	[["picture", 1.0], ["sound", 0.9], ["mouse and keyboard", 1.9]].forEach(([t, w]) => { pill(s, px, 5.89, w, 0.36, t, K.line, { color: K.muted }); px += w + 0.08; });
	M(s, "used unmodified, run as a child process", px + 0.2, 5.89, 4.4, 0.36, { valign: "middle", fontSize: 10.5 });
}

// =============================================================================================
// 3. One window, every feature a page
// =============================================================================================
{
	const s = slide({ label: "One window", kicker: "the product",
		title: "One window on the desktop: everything is reached from here",
		chip: ["tested on one phone, one laptop", K.muted],
		say: "PhoneFusion is one window on the desktop, and every feature is a page in it. Home opens the phone's screen in its own window, with mouse, keyboard and two-finger swipes, and the laptop's fingerprint reader unlocks it. " +
			"Send files queues files to the phone and checks each one by SHA-256. The OS monitor is where the operating-system work can be watched live. After one cable connection the session moves to Wi-Fi by itself.",
		ask: "Picture, sound and basic input come from scrcpy 5.2, unmodified. Sound on the laptop was checked by ear, not by instrument. File sending is laptop to phone only. The phone's own screen is not shown in this deck on purpose.",
		sources: "docs/COMPATIBILITY.md section 1 (tested features); compat/devices.md (wireless, unlock, file sending). Screenshot: the app's window with the OS monitor page open, 31 December.",
	});
	const res = annotate(s, "one-interface", { x: MX, y: 1.7, w: 8.2, h: 5.0 }, "The PhoneFusion window: pages on the left, the OS monitor open");
	key(s, res, 9.05, 1.75, RIGHT - 9.05, { twoLine: true, rowH: 0.62, fs: 12.5 });
	SCRIPT[SCRIPT.length - 1].placeholder = res.placeholder;
}

// =============================================================================================
// 4. The main idea
// =============================================================================================
section("The system");
{
	const s = slide({ label: "The main idea", kicker: "the main idea",
		title: "PhoneFusion plays the role of an operating system for the phone session",
		say: "This is the main idea. A phone session is not one program. It is a small system of cooperating processes and threads: the mirroring engine, the debugging tool, a touch injector, a statistics agent, one process per file. " +
			"PhoneFusion does for them what an operating system does for its processes. It creates them, keeps them alive, lets them communicate, schedules their work, guards their shared state, and bounds their memory. The rest of the talk takes these six in order.",
		sources: "OsCatalogue.cs (the concepts and the mechanism for each).",
	});
	const hx = 4.72, hw = 3.9, hy = 3.0, hh = 1.75;
	panel(s, hx, hy, hw, hh, { fill: K.panel2, line: K.acc, lw: 2 });
	T(s, "PhoneFusion", hx, hy + 0.2, hw, 0.55, { fontSize: 28, bold: true, align: "center" });
	T(s, "the operating system\nof the phone session", hx, hy + 0.8, hw, 0.8, { fontSize: 15, color: K.muted, align: "center" });
	T(s, "A phone session is not one program", hx - 0.3, 1.95, hw + 0.6, 0.4, { fontSize: 17, bold: true, align: "center" });
	M(s, "it is these processes, and their threads", hx - 0.3, 5.0, hw + 0.6, 0.25, { align: "center", fontSize: 10.5 });
	["bridge", "mirror", "touch", "agent", "file"].forEach((t, i) => pill(s, hx + 0.02 + i * 0.78, 5.32, 0.72, 0.34, t, K.acc));
	const roles = [
		["Creates processes", "every child started suspended, inside one job object"],
		["Keeps them alive", "waits, collects exit codes, restarts with back-off"],
		["Lets them communicate", "pipes to each child; a control link with heartbeats"],
		["Schedules their work", "seven policies on the file queue; a chunk is the time slice"],
		["Guards shared state", "mutexes, bounded buffers, locks in ranked order"],
		["Bounds their memory", "a fixed pool of 29 equal buffers"],
	];
	const cwid = 3.75, ch = 1.3;
	roles.forEach(([a, b], i) => {
		const left = i < 3, x = left ? MX : RIGHT - cwid, y = 1.95 + (i % 3) * 1.55;
		panel(s, x, y, cwid, ch);
		step(s, i + 1, x + 0.2, y + 0.18, 0.36);
		T(s, a, x + 0.7, y + 0.15, cwid - 0.85, 0.4, { fontSize: 17, bold: true, valign: "middle" });
		T(s, b, x + 0.2, y + 0.68, cwid - 0.4, 0.55, { fontSize: 12, color: K.muted });
		const cy = y + ch / 2, hyy = Math.min(Math.max(cy, hy + 0.25), hy + hh - 0.25);
		arrow(s, left ? x + cwid : x, cy, left ? hx : hx + hw, hyy, { head: false, color: K.line });
	});
}

// =============================================================================================
// 5. Architecture
// =============================================================================================
{
	const s = slide({ label: "Architecture", kicker: "architecture",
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
	M(s, "parent process: the supervisor", 0.95, 2.5, 2.55, 0.25, { color: K.acc, fontSize: 10 });
	["mouse-hook", "touchpad-swipe", "transfer-link (scheduler)", "reader: 1 per pipe", "waiter: 1 per child"].forEach((t, i) => pill(s, 0.95, 2.9 + i * 0.52, 2.45, 0.4, t, K.thr));
	frame(s, 4.55, 1.98, 3.87, 3.62, { line: K.acc, dash: "dash" });
	M(s, "job object: kill on close", 4.7, 2.04, 3.5, 0.25, { color: K.acc });
	const kids = [
		["debug bridge", "private server", "stdout"],
		["mirror", "open source, unmodified", "stdout"],
		["touch", "a shell on the phone", "stdin+stdout"],
		["agent", "binary records out", "stdout"],
		["file", "one process per file", "stdin"],
	];
	kids.forEach(([a, b, p], i) => {
		const y = rowY[i];
		panel(s, 4.7, y, 3.57, rh, { line: K.acc, lw: 1.5 });
		T(s, a, 4.82, y, 1.25, rh, { fontSize: 13.5, bold: true, valign: "middle" });
		M(s, b, 6.05, y, 2.2, rh, { valign: "middle", fontSize: 9.5 });
		if (p === "stdin") pipe(s, 3.55, y + rh / 2 + 0.07, 4.7, y + rh / 2 + 0.07);
		else pipe(s, 4.7, y + rh / 2 + 0.07, 3.55, y + rh / 2 + 0.07, { both: p === "stdin+stdout" });
		M(s, p, 3.55, y + 0.02, 1.0, 0.22, { fontSize: 9.5, align: "center", color: K.text });
	});
	M(s, "USB or\nWi-Fi", 8.62, top + 0.1, 0.76, 0.45, { align: "center", color: K.text, fontSize: 10.5 });
	frame(s, 9.4, top, RIGHT - 9.4, 5.25, { line: K.blue });
	M(s, "PHONE  ·  Android 15", 9.55, top + 0.1, 3, 0.25, { color: K.text, fontSize: 11.5, bold: true });
	const phone = [["debugging service", "the phone end of the bridge"], ["screen server", "screen to video, sound"], ["agent: touch injector", "app_process, shell user"],
		["agent: statistics", "shell user, reads /proc"], ["Download/PhoneFusion", "temp name, SHA-256, rename"]];
	const px = 9.55, pw = RIGHT - 9.4 - 0.3;
	phone.forEach(([a, b], i) => {
		const y = rowY[i];
		phoneBox(s, px, y, pw, rh, a, b, { fs: 12.5, sfs: 10, subMono: true });
		arrow(s, 8.27, y + rh / 2, px, y + rh / 2, { color: K.muted, both: i !== 4, w: 1.25 });
	});
	M(s, "bridge", 8.4, rowY[0] + 0.02, 1.1, 0.2, { align: "center", fontSize: 9 });
	phoneBox(s, px, 5.68, pw, rh, "companion app", "foreground service", { fs: 12.5, sfs: 10, subMono: true });
	panel(s, px, 6.32, pw, 0.36, { fill: K.panel2, line: K.blue });
	M(s, "Linux kernel: /proc, scheduling groups", px, 6.32, pw, 0.36, { align: "center", valign: "middle", fontSize: 10, color: K.text });
	sock(s, 2.17, 5.94, 2.17, 5.6);
	sock(s, 2.17, 5.94, px, 5.94);
	M(s, "control link: a socket, heartbeat every 2 s", 2.35, 6.02, 6.2, 0.22, { color: K.text, fontSize: 10 });
	M(s, "grey lines: carried by the debug bridge", 0.8, 6.48, 5, 0.22, { fontSize: 10 });
}

// =============================================================================================
// 6. Process management
// =============================================================================================
section("Operating-system mechanisms");
{
	const s = slide({ label: "Process management", kicker: "1  ·  process management",
		title: "Every child is created suspended, watched, and restarted",
		chip: MEASURED,
		say: "Windows has no fork. A child is made with CreateProcess, and I create it suspended. Before it runs one instruction it goes into a job object, then it is resumed, so anything it starts is in the job too. The job is set to kill on close: if PhoneFusion exits or crashes, the kernel ends every child. No orphans. " +
			"One thread waits on each child and collects its exit code. No zombies. After a failure the supervisor backs off and restarts, and gives up after more than five failures in a minute. Below is the app's own record of one kill: exit code collected at 169 milliseconds, a new process running at 427.",
		ask: "The window itself is visible again in about 2 seconds (1.5 to 2.3 over three kills), because the engine then has to reach its first frame. The delay starts at 250 milliseconds for the mirror and doubles up to 4 seconds. Before a restart the supervisor waits until the phone is connected and authorised, so a pulled cable is a wait and is not counted as a failure. Killing the whole app with a live session left no engine or ADB process behind.",
		sources: "compat/devices.md, 31 December ('exit code 1 collected at 169 ms, delay 250 ms chosen, new process running at 427 ms'); 29 December ('1.5 to 2.3 s over three kills'; 'No engine or ADB process left behind'). RestartPolicy.cs for 250 ms, 4 s, five failures in 60 s. Screenshot: the Processes view of that session.",
	});
	const y = 2.02, bw = 1.62, bh = 0.7, gap = 0.48;
	const st = [["created", "suspended"], ["in the job", "object"], ["resumed", ""], ["running", ""], ["exited", "code collected"], ["back-off", "delay doubles"]];
	const xs = st.map((_, i) => MX + i * (bw + gap));
	st.forEach(([a, b], i) => {
		node(s, xs[i], y, bw, bh, a, b, { fs: 14, sfs: 11, line: i === 3 ? K.green : K.line, lw: i === 3 ? 1.5 : 1 });
		step(s, i + 1, xs[i] - 0.1, y - 0.13);
		if (i > 0) arrow(s, xs[i - 1] + bw, y + bh / 2, xs[i], y + bh / 2);
	});
	["CreateProcess", "AssignProcessToJobObject", "ResumeThread", "WaitForSingleObject", "GetExitCodeProcess", ""].forEach((c, i) => { if (c) M(s, c, xs[i] - 0.22, y + bh + 0.05, bw + 0.44, 0.22, { fontSize: 9.5, align: "center" }); });
	const ry = 1.82;
	arrow(s, xs[5] + bw / 2, y, xs[5] + bw / 2, ry, { head: false });
	arrow(s, xs[5] + bw / 2, ry, xs[0] + bw / 2, ry, { head: false });
	arrow(s, xs[0] + bw / 2, ry, xs[0] + bw / 2, y);
	M(s, "restart, once the phone is connected again", 4.2, ry - 0.23, 5, 0.2, { align: "center", color: K.text, fontSize: 10 });
	const ex = xs[4], by = 3.18;
	arrow(s, ex + 0.4, y + bh + 0.28, ex + 0.4, by + 0.25, { head: false });
	arrow(s, ex + 0.4, by + 0.25, ex - 0.2, by + 0.25);
	node(s, ex - 2.1, by, 1.9, 0.5, "stopped", "exit code 0: user closed it", { fs: 12.5, sfs: 10 });
	arrow(s, ex + 1.25, y + bh + 0.28, ex + 1.25, by + 0.25, { head: false, color: K.red });
	arrow(s, ex + 1.25, by + 0.25, ex + 1.85, by + 0.25, { color: K.red });
	node(s, ex + 1.85, by, RIGHT - ex - 1.85, 0.5, "crash loop: give up", "over 5 failures in 60 s", { fs: 12.5, sfs: 10, line: K.red, lw: 1.5 });
	// The app's own record of one kill
	M(s, "the app's record: the mirror process ended on purpose", MX, 3.98, 7, 0.22, { fontSize: 10.5 });
	const res = annotate(s, "recovery", { x: MX, y: 4.25, w: 7.3, h: 2.5 }, "The Processes view: time since the kill and what happened at each moment");
	big(s, "427 ms", "from the kill to a new running process", 8.2, 3.95, 4.5, { size: 44, gap: 0.82, lh: 0.3 });
	key(s, res, 8.2, 5.2, 4.5, { rowH: 0.39 });
}

// =============================================================================================
// 7. Inter-process communication
// =============================================================================================
{
	const s = slide({ label: "Inter-process communication", kicker: "2  ·  inter-process communication",
		chip: MEASURED,
		say: "Every child's standard output is an anonymous pipe, read on its own thread. The touch injector and the file processes also get a pipe as standard input. The control link is a socket with a heartbeat every 2 seconds; 6 seconds of silence closes it, and it reconnects with growing delays. " +
			"The finding on the right: on Windows, raw bytes through the debugging tool's shell are altered. Input ends at byte 1A hexadecimal, the old end-of-file character. On output, a byte is added after every line feed. I caught it with a loop test: 320,000 samples sent, 322,156 returned. As Base64 text lines, all 320,000 came back identical.",
		ask: "Files do not go through the shell. They use adb exec-in, checked first with a file holding every byte value plus runs of 1A, carriage return, line feed and zero, and with 3 megabytes of random bytes; SHA-256 matched in both cases. The raw path had a signal-to-noise ratio of minus 6.9 decibels: that was the crackling heard in the first calls. The control link's frame has a 10-byte header: length, channel, type, sequence number. Its handshake was measured at 49 milliseconds. Reconnect delays are 1, 2, 4 and 8 seconds, then every 15. A second pipe fault: a child once inherited another child's pipe end, so end-of-file never came; each child now inherits exactly its own two handles.",
		sources: "compat/devices.md: 'Call audio: the crackling found by a loop test' (320,000 / 322,156 / 319,943 / -6.9 dB / three runs of three); 'input stopped after 11 bytes, at the first 0x1A'; 'Handshake in 49 ms'; file-sending section (exec-in checked with every byte value). ControlConnection.cs and OsCatalogue 'liveness' for 2 s, 6 s and the reconnect delays.",
	});
	// Left: pipes
	M(s, "pipes: the parent and each child", MX, 1.75, 5.5, 0.22, { color: K.text });
	proc(s, MX, 2.2, 1.9, 2.0, "PhoneFusion", "parent", { fs: 16, sfs: 12 });
	proc(s, 4.3, 2.2, 1.9, 2.0, "child", "one of five kinds", { fs: 16, sfs: 12 });
	pipe(s, 4.3, 2.8, 2.5, 2.8, { w: 2 });
	M(s, "pipe: child's output", 2.5, 2.5, 1.8, 0.22, { align: "center", color: K.text, fontSize: 9.5 });
	pipe(s, 2.5, 3.6, 4.3, 3.6, { w: 2 });
	M(s, "pipe: child's input", 2.5, 3.68, 1.8, 0.22, { align: "center", color: K.text, fontSize: 9.5 });
	pill(s, MX, 4.5, 2.9, 0.42, "one reader thread per pipe", K.thr, { fs: 11 });
	arrow(s, 6.65, 1.8, 6.65, 5.6, { head: false, color: K.line, w: 1 });
	// Right: the heartbeat
	M(s, "control link, a socket: silence means failure", 7.1, 1.75, 5.5, 0.22, { color: K.text });
	const ax = 7.25, sc = 0.36, ay = 3.25, tx = (t) => ax + t * sc;
	arrow(s, ax, ay, tx(14.6), ay, { head: false, color: K.line, w: 1 });
	[0, 2, 4].forEach((t) => {
		s.addShape(pres.ShapeType.ellipse, { x: tx(t) - 0.13, y: ay - 0.13, w: 0.26, h: 0.26, fill: { color: K.green }, line: { color: K.green, width: 0 } });
		M(s, t + " s", tx(t) - 0.3, ay + 0.22, 0.6, 0.22, { align: "center", fontSize: 11 });
	});
	T(s, "heartbeats", tx(0) - 0.13, ay - 0.75, 1.4, 0.3, { fontSize: 13, color: K.green });
	s.addShape(pres.ShapeType.rect, { x: tx(4) + 0.18, y: ay - 0.07, w: tx(10) - tx(4) - 0.3, h: 0.14, fill: { color: K.red }, line: { color: K.red, width: 0 } });
	T(s, "6 seconds of silence", tx(4) + 0.18, ay - 0.75, 2.2, 0.3, { fontSize: 13, color: K.red });
	s.addShape(pres.ShapeType.rect, { x: tx(10) - 0.09, y: ay - 0.22, w: 0.18, h: 0.44, fill: { color: K.red }, line: { color: K.red, width: 0 } });
	M(s, "closed", tx(10) - 0.4, ay + 0.3, 0.8, 0.22, { align: "center", fontSize: 11, color: K.red });
	[11, 13].forEach((t) => s.addShape(pres.ShapeType.ellipse, { x: tx(t) - 0.11, y: ay - 0.11, w: 0.22, h: 0.22, fill: { color: K.bg }, line: { color: K.text, width: 1.5 } }));
	M(s, "tries again", tx(11) - 0.15, ay - 0.68, 1.4, 0.22, { fontSize: 11, color: K.text });
	T(s, "It tries again after 1, 2, 4 and 8 seconds.", 7.1, 4.5, 5.5, 0.4, { fontSize: 14, color: K.muted, valign: "middle" });
}

// =============================================================================================
// 7b. A finding about pipes
// =============================================================================================
{
	const s = slide({ label: "A finding about pipes", kicker: "2  ·  inter-process communication",
		chip: MEASURED,
		say: "This finding cost a day. On Windows, raw bytes sent through the shell of the debug bridge (adb shell) are altered. Input ends at the first byte 1A hexadecimal, the old end-of-file character: only 11 bytes of sound got through. On output a byte is added after every line-feed byte. I found it with a loop test: a known tone, 20 seconds at 16 kilohertz, sent to the phone and back. 320,000 samples went out, 322,156 came back and 319,943 differed; the signal-to-noise ratio was minus 6.9 decibels, which was the crackling heard in the first calls. Sent as Base64 text lines, all 320,000 were identical, three runs of three. Files do not use the shell: they go through adb exec-in, checked first with a file holding every byte value and by SHA-256.",
		sources: "compat/devices.md: 'Call audio: the crackling found by a loop test' (320,000 / 322,156 / 319,943 / -6.9 dB / three runs of three); 'input stopped after 11 bytes, at the first 0x1A'; file-sending section (exec-in checked with every byte value).",
	});
	const cell = (x, y, t, mode) => {
		const col = mode === "bad" ? K.red : mode === "lost" ? K.line : K.muted;
		panel(s, x, y, 0.56, 0.5, { r: 0.03, line: col, lw: mode === "bad" ? 2 : 1, dash: mode === "lost" ? "dash" : "solid", fill: K.bg });
		M(s, t, x, y, 0.56, 0.5, { align: "center", valign: "middle", fontSize: 13, color: mode === "bad" ? K.red : mode === "lost" ? K.line : K.text, bold: mode === "bad" });
	};
	const bx0 = 3.3;
	T(s, "to the phone", MX, 1.85, 2.6, 0.5, { fontSize: 16, bold: true, valign: "middle" });
	["..", "..", "..", "1A", "..", "..", "..", ".."].forEach((t, i) => cell(bx0 + i * 0.64, 1.85, t, i === 3 ? "bad" : i > 3 ? "lost" : "ok"));
	T(s, "the input stops at the first 1A byte", bx0 + 8 * 0.64 + 0.2, 1.85, 4.1, 0.5, { fontSize: 14, color: K.red, valign: "middle" });
	T(s, "from the phone", MX, 2.6, 2.6, 0.5, { fontSize: 16, bold: true, valign: "middle" });
	["..", "0A", "+1", "..", "..", "0A", "+1", ".."].forEach((t, i) => cell(bx0 + i * 0.64, 2.6, t, t === "+1" ? "bad" : "ok"));
	T(s, "a byte is added after every line feed", bx0 + 8 * 0.64 + 0.2, 2.6, 4.1, 0.5, { fontSize: 14, color: K.red, valign: "middle" });
	M(s, "the test: a known tone sent to the phone and back, counted in samples", MX, 3.5, CW, 0.22, { color: K.text });
	[["sent", 320000, "320,000", K.line, K.text], ["back, as raw bytes", 322156, "322,156, and 319,943 of them differ", K.red, K.red], ["back, as text lines", 320000, "320,000, all identical", K.green, K.green]].forEach(([lab, v, txt, col, tc], i) => {
		const y = 3.9 + i * 0.6;
		T(s, lab, MX, y, 2.6, 0.42, { fontSize: 15, color: K.muted, valign: "middle" });
		const w = 4.6 * (v / 322156);
		s.addShape(pres.ShapeType.rect, { x: bx0, y: y + 0.05, w, h: 0.32, fill: { color: col }, line: { color: col, width: 0 } });
		T(s, txt, bx0 + w + 0.15, y, 4.4, 0.42, { fontSize: 15, color: tc, valign: "middle", bold: true });
	});
	chip(s, "before: raw bytes", K.red, bx0, 6.0, 2.2);
	arrow(s, bx0 + 2.3, 6.15, bx0 + 2.9, 6.15, { color: K.text });
	chip(s, "after: text lines", K.green, bx0 + 3.0, 6.0, 2.2);
}

// =============================================================================================
// 8. Threads and synchronisation
// =============================================================================================
{
	const s = slide({ label: "Threads and synchronisation", kicker: "3  ·  threads and synchronisation",
		title: "Producer-consumer twice: one queue may grow, one buffer must not",
		chip: MEASURED,
		say: "Two producer-consumer pairs with opposite choices. On top, the touchpad. Windows makes the pointer wait while the mouse hook answers, so the hook has its own thread at the highest priority. It only decides and queues; a second thread does the slow sending. That queue may grow, because blocking the producer would freeze the laptop's pointer. " +
			"Below is the app's live view while a file is sent. Reader, hash and send stages are joined by bounded buffers of two chunks. Here both buffers are full and the reader is blocked. That is back-pressure. The buffer is built by hand twice, as a monitor and with semaphores.",
		ask: "Over three measured runs 518 chunks went through the buffers and a producer blocked 328 times; the screenshot shows 104 at that moment of one run. The monitor is a mutex with condition variables; the other construction is two counting semaphores and a mutex. Either can be chosen while the app runs and carries the real file data. Mutual exclusion elsewhere: three threads write to the touch injector's pipe, under one lock, a whole line at a time; a named mutex allows one copy of the app per user. A readers-writer lock is written and tested but not connected.",
		sources: "compat/devices.md file-sending section ('518 chunks', 'blocked 328 times'); OsCatalogue 'threads', 'locks', 'bounded-buffer'; ClickWatcher.cs and TouchpadSwipe.cs for thread names and priorities. Screenshots: the In parallel view during the 31 December session.",
	});
	M(s, "touchpad: the producer must never wait", MX, 1.57, 7, 0.22, { color: K.text, fontSize: 11 });
	const y1 = 1.8, h1 = 0.78;
	node(s, MX, y1, 2.1, h1, "Windows mouse hook", "called for every movement", { fs: 13, sfs: 10.5 });
	thread(s, 3.2, y1, 2.6, h1, "thread: mouse-hook", "highest priority: decides, queues", { fs: 13, sfs: 10.5 });
	node(s, 6.3, y1, 1.9, h1, "queue", "allowed to grow", { fs: 13, sfs: 10.5, dash: "dash" });
	thread(s, 8.7, y1, 2.6, h1, "thread: touchpad-swipe", "above normal: waits, sends", { fs: 13, sfs: 10.5 });
	proc(s, 11.8, y1, RIGHT - 11.8, h1, "touch", "child", { fs: 13, sfs: 10.5 });
	[[2.7, 3.2], [5.8, 6.3], [8.2, 8.7]].forEach(([a, b]) => arrow(s, a, y1 + h1 / 2, b, y1 + h1 / 2));
	pipe(s, 11.3, y1 + h1 / 2, 11.8, y1 + h1 / 2);
	M(s, "pipe", 11.25, y1 + 0.08, 0.6, 0.2, { align: "center", fontSize: 9, color: K.text });

	M(s, "sending a file: the producer must wait when the buffer is full (live view)", MX, 2.82, 9, 0.22, { color: K.text, fontSize: 11 });
	const r1 = annotate(s, "parallel-pipeline", { x: MX, y: 3.08, w: CW, h: 1.25 }, "The In parallel view: reader blocked, buffer full, hash blocked, buffer full, send running");
	const r2 = annotate(s, "parallel-counts", { x: MX, y: 4.5, w: 6.75, h: 2.3 }, "The In parallel view: buffer counts and the pool of 29 blocks");
	key(s, { placeholder: r1.placeholder || r2.placeholder, items: r1.items.concat(r2.items) }, 7.6, 4.5, RIGHT - 7.6, { rowH: 0.33, fs: 11.5 });
	chip(s, "monitor", K.muted, 7.6, 6.5, 1.0);
	chip(s, "semaphores + mutex", K.muted, 8.7, 6.5, 2.1);
	M(s, "built by hand, both", 10.9, 6.5, 1.9, 0.3, { valign: "middle", fontSize: 9.5 });
}

// =============================================================================================
// 9. CPU scheduling
// =============================================================================================
{
	const s = slide({ label: "CPU scheduling", kicker: "4  ·  CPU scheduling",
		title: "Real CPU scheduling: the link is the processor, each file a process",
		chip: MEASURED,
		say: "One slow link carries every file, so which file goes next is a scheduling decision. The link is the processor, a file is a process, its size is the burst time, and one chunk of 256 kibibytes is the time slice. After every chunk the scheduler picks the next file under one of seven policies. " +
			"This is a screenshot of a real run under shortest remaining time first. One: a 24 megabyte file is going. Two: three small files arrive and it is pre-empted at the next chunk boundary. Three: they go shortest first. Four: the large file resumes. Waiting, turnaround and response are measured per file.",
		ask: "The seven policies: first come first served, shortest job first, shortest remaining time first, longest job first, longest remaining time first, Round Robin with a quantum of four chunks, and priority with ageing, where a waiting file gains one level every 10 seconds so it cannot starve. The small files arrived at 2.3 seconds; the 20 kilobyte file waited a tenth of a second. One pre-emption, four context switches; every file's SHA-256 matched. At most four files are in progress at once: admission control. Response is first chunk minus arrival; turnaround is last byte handed over minus arrival; waiting is turnaround minus time on the link.",
		sources: "compat/devices.md, scheduling table, run A (SRTF: 1.26 / 3.49 / 0.55, 4 switches, 1 pre-emption, 3.0 MB/s; 'pre-empted at 2.4 s'; per-file waits 0.10, 0.42, 1.70, 2.84 s). Screenshot: the Scheduling view of that run.",
	});
	const res = annotate(s, "scheduling", { x: MX, y: 1.7, w: CW, h: 3.85 }, "The Scheduling view: Gantt chart of four files under SRTF and the measured times per file");
	key(s, res, MX, 5.68, CW, { cols: 3, rowH: 0.55, twoLine: true });
}

// =============================================================================================
// 10. Choosing a policy
// =============================================================================================
{
	const s = slide({ label: "Choosing a policy", kicker: "4  ·  CPU scheduling",
		chip: ["simulated on the recorded workload", K.amber],
		say: "Live runs cannot be compared fairly: the Wi-Fi link was twice as fast in one run as in the next. So the app records the real arrivals and sizes and replays that workload under every policy. The green bar is measured; the amber bars are simulated. " +
			"Here three equal files were sent with Round Robin. Measured waiting was 1.06 seconds, simulated 1.02. First come first served waits 0.57. Round Robin answers sooner but everyone waits longer. The rule is stated: lowest average wait, then fewest switches. With mixed sizes the answer becomes shortest remaining time first.",
		ask: "For the mixed workload of five files the replay gave shortest remaining time first 1.67 seconds against 2.86 for first come first served, 41 percent less. The replay is given the measured link speed and a fixed cost per file fitted from the delivered files. It does not model the limit of four files in progress. The live link speeds were 3.0 and 6.7 megabytes a second.",
		sources: "Round Robin workload: compat/devices.md run C (measured 1.06 s, 7.0 MB/s) and the app's policy table in the screenshot of that run (simulated rows). Mixed workload: the app's verdict in the screenshot of run H ('SRTF 1.67 s, 41% less than FCFS 2.86 s', 5 files). Link speeds: devices.md runs A and B. Rule: PolicyAdvisor.cs.",
	});
	M(s, "average waiting time in seconds, three equal files arriving together; shorter is better", MX, 1.7, CW, 0.22, { color: K.text });
	const data = [
		["Round Robin", 1.06, "measured", K.green],
		["FCFS", 0.57, "recommended: fewest switches", K.amber],
		["SJF", 0.57, "", K.amber], ["SRTF", 0.57, "", K.amber], ["LJF", 0.57, "", K.amber],
		["Round Robin", 1.02, "", K.amber],
		["Priority with ageing", 1.11, "", K.amber], ["LRTF", 1.13, "", K.amber],
	];
	const lw = 2.7, bx = MX + lw + 0.12, scale = 5.4 / 1.2, y0 = 2.15, pitch = 0.53;
	data.forEach(([name, v, note, col], i) => {
		const y = y0 + i * pitch + (i > 0 ? 0.14 : 0);
		T(s, name, MX, y, lw, 0.38, { fontSize: 14, align: "right", valign: "middle", color: i === 0 ? K.text : K.muted, bold: i === 0 });
		s.addShape(pres.ShapeType.rect, { x: bx, y: y + 0.04, w: v * scale, h: 0.3, fill: { color: col }, line: { color: col, width: 0 } });
		T(s, [{ text: v.toFixed(2) + " s", options: { bold: true } }, { text: note ? "   " + note : "", options: { color: i === 0 ? K.green : K.muted, fontSize: 12 } }], bx + v * scale + 0.12, y, 3.6, 0.38, { fontSize: 14, valign: "middle" });
	});
	arrow(s, bx, y0 - 0.02, bx, y0 + 8 * pitch + 0.1, { head: false, color: K.line, w: 1 });
	M(s, "simulated", MX, y0 + 0.62, 0.9, 0.2, { fontSize: 9.5, color: K.amber });
	panel(s, 10.2, 3.6, RIGHT - 10.2, 1.5, { fill: K.panel2 });
	M(s, "the rule", 10.4, 3.7, 2, 0.22, { color: K.acc });
	T(s, "Lowest average wait, then fewest switches.", 10.4, 4.0, RIGHT - 10.6, 1.0, { fontSize: 14 });
}

// =============================================================================================
// 11. Deadlock
// =============================================================================================
{
	const s = slide({ label: "Deadlock", kicker: "5  ·  deadlock",
		title: "Deadlock: prevented by lock order; detection and recovery demonstrated",
		say: "Sending files shares two things between threads, the transfer table and the phone's folder, each behind a lock. Deadlock needs four conditions at once, and I remove circular wait: every lock has a rank, and the lock manager refuses any request that is not in rising rank. That is prevention, on the left, and it is in force. During real transfers nothing was refused and no cycle was found. " +
			"Since the product cannot deadlock, detection and recovery are a demonstration, on the right. Two real threads take the locks in opposite orders. Steps one to four form the cycle. At step five the manager finds it in its wait-for graph, and the victim releases its lock, backs off and retries.",
		ask: "In the recorded demonstration run the cycle was found at 2.61 milliseconds, the victim backed off 30 milliseconds, and both threads had finished at 35.39 milliseconds. The check happens before a thread waits: would this wait close a cycle? In the live session the two locks were taken 336 and 10 times. The Banker's algorithm is not used, because it needs every thread's maximum claim in advance and this program does not have that.",
		sources: "LockManager.cs; OsCatalogue 'deadlock'. Live counters (taken 336 and 10 times, refused 0, cycles 0): the Deadlock view during the 31 December session. Demonstration times (2.61 ms, 30 ms back-off, 35.39 ms): a recorded demonstration run in the app's offline preview; laptop only, no phone involved.",
	});
	const lw = 5.75;
	chip(s, "in the product", K.green, MX, 1.7, 1.75);
	T(s, "Prevention: ranked lock order", MX + 1.95, 1.68, 3.8, 0.34, { fontSize: 16, bold: true });
	node(s, MX + 0.2, 2.25, 2.2, 0.8, "transfer table", "lock, rank 10", { fs: 14, sfs: 11, subMono: true });
	node(s, MX + 3.3, 2.25, 2.2, 0.8, "phone folder", "lock, rank 20", { fs: 14, sfs: 11, subMono: true });
	arrow(s, MX + 2.4, 2.5, MX + 3.3, 2.5, { color: K.green, w: 2 });
	M(s, "allowed", MX + 2.4, 2.24, 0.9, 0.2, { align: "center", color: K.green, fontSize: 9.5 });
	arrow(s, MX + 3.3, 2.82, MX + 2.4, 2.82, { color: K.red, w: 2, dash: "dash" });
	M(s, "refused", MX + 2.4, 2.86, 0.9, 0.2, { align: "center", color: K.red, fontSize: 9.5 });
	M(s, "a thread may take locks only in rising rank", MX, 3.22, lw, 0.22, { align: "center", fontSize: 10.5, color: K.text });
	const conds = ["mutual exclusion", "hold and wait", "no pre-emption", "circular wait"];
	conds.forEach((c, i) => {
		const x = MX + i * 1.45, last = i === 3;
		pill(s, x, 3.75, 1.38, 0.38, c, last ? K.red : K.line, { fs: 9.5, color: last ? K.red : K.muted, dash: last ? "dash" : "solid" });
	});
	arrow(s, MX + 3 * 1.45 + 0.12, 3.94, MX + 3 * 1.45 + 1.26, 3.94, { color: K.red, head: false, w: 1.5 });
	M(s, "four conditions: one removed", MX, 4.2, lw, 0.22, { fontSize: 10, align: "right", color: K.red });
	panel(s, MX, 4.75, lw, 2.0);
	M(s, "during real transfers", MX + 0.25, 4.85, 4, 0.22, { color: K.text });
	big(s, "0", "requests refused", MX + 0.25, 5.08, 2.4, { size: 48, gap: 0.92, lfs: 13, lh: 0.3 });
	big(s, "0", "cycles found", MX + 2.95, 5.08, 2.4, { size: 48, gap: 0.92, lfs: 13, lh: 0.3 });

	const rx = 6.85, rw = RIGHT - rx;
	frame(s, rx, 1.58, rw, 5.17, { line: K.amber, dash: "dash" });
	chip(s, "demonstration", K.amber, rx + 0.25, 1.7, 1.65, { dash: "dash" });
	T(s, "Detection and recovery", rx + 2.1, 1.68, 3.6, 0.34, { fontSize: 16, bold: true });
	const gx = rx + 0.45, gy = 2.3, nw = 1.9, nh = 0.7, dx = 3.1, dy = 1.5;
	thread(s, gx, gy, nw, nh, "send 1", "thread", { fs: 13.5, sfs: 10.5, subMono: true, r: 0.35 });
	node(s, gx + dx, gy, nw, nh, "transfer table", "lock, rank 10", { fs: 13.5, sfs: 10.5, subMono: true });
	thread(s, gx + dx, gy + dy, nw, nh, "send 2", "thread", { fs: 13.5, sfs: 10.5, subMono: true, r: 0.35 });
	node(s, gx, gy + dy, nw, nh, "phone folder", "lock, rank 20", { fs: 13.5, sfs: 10.5, subMono: true });
	arrow(s, gx + dx, gy + nh / 2, gx + nw, gy + nh / 2, { color: K.text });
	step(s, 1, gx + nw + 0.08, gy + 0.02, 0.26);
	M(s, "is held by", gx + nw + 0.35, gy + 0.04, dx - nw - 0.4, 0.22, { color: K.text, fontSize: 10 });
	arrow(s, gx + nw, gy + dy + nh / 2, gx + dx, gy + dy + nh / 2, { color: K.text });
	step(s, 2, gx + nw + 0.08, gy + dy + 0.02, 0.26);
	M(s, "is held by", gx + nw + 0.35, gy + dy + 0.04, dx - nw - 0.4, 0.22, { color: K.text, fontSize: 10 });
	arrow(s, gx + nw / 2, gy + nh, gx + nw / 2, gy + dy, { color: K.red, dash: "dash" });
	step(s, 3, gx + nw / 2 + 0.1, gy + nh + 0.27, 0.26);
	M(s, "waits for", gx + nw / 2 + 0.42, gy + nh + 0.29, 0.9, 0.22, { color: K.red, fontSize: 10 });
	arrow(s, gx + dx + nw / 2, gy + dy, gx + dx + nw / 2, gy + nh, { color: K.red, dash: "dash" });
	step(s, 4, gx + dx + nw / 2 - 0.36, gy + nh + 0.27, 0.26);
	M(s, "requests", gx + dx + nw / 2 - 1.3, gy + nh + 0.29, 0.88, 0.22, { color: K.red, fontSize: 10, align: "right" });
	T(s, "cycle", gx + nw + 0.2, gy + nh + 0.22, dx - nw - 0.4, 0.35, { align: "center", color: K.red, bold: true, fontSize: 15 });
	// step 5: recovery, as a short timeline
	const ty = 5.4;
	step(s, 5, rx + 0.3, ty, 0.3);
	T(s, "cycle found before the thread waits; the victim gives way", rx + 0.72, ty - 0.03, rw - 1.0, 0.36, { fontSize: 13, bold: true, valign: "middle" });
	const tl = [["2.61 ms", "cycle detected"], ["+30 ms", "send 2 backs off"], ["35.39 ms", "both finished"]];
	tl.forEach(([a, b], i) => {
		const x = rx + 0.3 + i * 1.83;
		pill(s, x, ty + 0.5, 1.7, 0.34, a, K.amber, { color: K.amber });
		M(s, b, x, ty + 0.88, 1.7, 0.22, { align: "center", fontSize: 9.5, color: K.text });
		if (i < 2) arrow(s, x + 1.7, ty + 0.67, x + 1.83, ty + 0.67, { head: false, color: K.amber });
	});
}

// =============================================================================================
// 12. Memory management
// =============================================================================================
{
	const s = slide({ label: "Memory management", kicker: "6  ·  memory management",
		chip: MEASURED,
		say: "All chunk memory comes from one pool: 29 buffers of 256 kibibytes, about 7 megabytes, created once and reused. Equal blocks leave no holes, the idea behind paging. In three measured runs at most 21 were in use and no request waited. " +
			"Sending a 120 megabyte file left the working set at about 200 megabytes, the same as before. Not used: first, best and worst fit, since one block size needs no fitting. Page replacement exists only as a tested block cache, so it is replay only.",
		ask: "Why 29: four files in progress, each with two buffers of two chunks and one chunk in each of three stages, plus one. So the pool is never the reason nothing moves; the bounded buffers are what make a reader wait. Without the pool, a new buffer per chunk would create gigabytes of garbage for a large file.",
		sources: "compat/devices.md file-sending section ('at most 21 of the 29 pool blocks were in use at once; no rent ever waited'; '120 MB ... working set stayed at about 200 MB'). SendEngine.cs for 29 = 4 x (2 x 2 + 3) + 1 and 256 KiB. OsCatalogue 'memory' and 'cache' (replay only).",
	});
	M(s, "the pool: 29 buffers of 256 KiB, made once, about 7 MB", MX, 1.75, 6.2, 0.22, { color: K.text });
	const sq = 0.5, sg = 0.1, gx = MX, gy = 2.15;
	for (let i = 0; i < 29; i++) {
		const x = gx + (i % 10) * (sq + sg), y = gy + Math.floor(i / 10) * (sq + sg), used = i < 21;
		s.addShape(pres.ShapeType.roundRect, { x, y, w: sq, h: sq, rectRadius: 0.06, fill: { color: used ? K.green : K.bg }, line: { color: used ? K.green : K.line, width: 1.25 } });
	}
	big(s, "21 of 29", "in use at the busiest moment", MX, 4.3, 3.0, { size: 40, gap: 0.78, lfs: 14, lh: 0.5 });
	big(s, "0", "requests that had to wait", MX + 3.3, 4.3, 2.6, { size: 40, gap: 0.78, lfs: 14, lh: 0.5 });
	const rx = 7.1, rw = RIGHT - rx;
	M(s, "memory in use by PhoneFusion, sending a 120 MB file", rx, 1.75, rw, 0.22, { color: K.text });
	[["before", "about 200 MB"], ["while sending", "about 200 MB"]].forEach(([a, b], i) => {
		const y = 2.3 + i * 1.0;
		T(s, a, rx, y, 1.7, 0.6, { fontSize: 15, color: K.muted, valign: "middle" });
		s.addShape(pres.ShapeType.rect, { x: rx + 1.75, y: y + 0.08, w: 2.2, h: 0.44, fill: { color: K.green }, line: { color: K.green, width: 0 } });
		T(s, b, rx + 4.05, y, 1.6, 0.6, { fontSize: 15, bold: true, valign: "middle" });
	});
	T(s, "unchanged", rx + 1.75, 4.3, 2.2, 0.6, { fontSize: 24, bold: true, color: K.green, align: "center" });
}

// =============================================================================================
// 13. Protection and the kernel interface
// =============================================================================================
{
	const s = slide({ label: "Protection and the kernel interface", kicker: "protection and the kernel interface",
		chip: LIVE,
		say: "Android gives an ordinary app no view of other processes. So the agent is not an installed app: the debugging shell starts it, and it runs as the shell user. The kernel decides access by identity. As that user the agent can read the files under /proc and report each process's priority, nice value and scheduling group, so the phone's own scheduler is observed live. " +
			"Where the kernel refuses, as with the pressure files, the dashboard says 'not allowed' and shows no zero. On the laptop the saved PIN is encrypted with a key that exists only after a Windows Hello fingerprint check.",
		ask: "Scheduling groups seen: top-app for the app on screen, foreground, background and others. PhoneFusion observes the phone's scheduler; it does not implement one that runs there. The agent reports the 40 busiest processes. Its own cost fell from about 16 to about 6 percent of one core after the process table was scanned every third sample. The PIN is encrypted with AES-256-GCM; the key is the SHA-256 of a Hello signature over a stored random challenge. The stated cost: whoever can pass Windows Hello on this account can recover the PIN.",
		sources: "compat/devices.md, 30 December ('40 processes with state, priority, nice value and scheduling group'; agent cost 'About 6% of one core', was 14 to 16%; pressure files 'Permission denied even to the shell user'); hotspot section ('need root ... refused for the shell user'). PinVault.cs for AES-256-GCM and the Hello signature. OsCatalogue 'kernel', 'phone-scheduler'.",
	});
	phoneBox(s, MX, 1.8, 2.5, 0.75, "debugging shell", "", { fs: 14 });
	phoneBox(s, MX + 3.1, 1.8, 2.3, 0.75, "app_process", "", { fs: 14 });
	phoneBox(s, MX + 6.0, 1.8, 4.2, 0.75, "our agent, as the shell user", "not an installed app", { fs: 14, sfs: 11.5 });
	arrow(s, MX + 2.5, 2.17, MX + 3.1, 2.17); arrow(s, MX + 5.4, 2.17, MX + 6.0, 2.17);
	arrow(s, MX + 8.1, 2.55, MX + 8.1, 2.95, { color: K.blue });
	M(s, "asks the kernel for files", MX + 8.3, 2.63, 3.0, 0.22, { fontSize: 10.5, color: K.text });
	[["allowed", K.green, "/proc/stat, /proc/meminfo, /proc/<pid>", "load on each core, memory, and each process's priority and group"],
		["refused", K.red, "/proc/pressure/*", "permission denied; the monitor says so and shows no zero"],
		["refused", K.red, "forced low-latency Wi-Fi commands", "these need root on this phone"]].forEach(([tag, col, a, b], i) => {
		const y = 3.0 + i * 0.95;
		panel(s, MX, y, CW, 0.82, { line: col });
		chip(s, tag, col, MX + 0.25, y + 0.26, 1.1);
		M(s, a, MX + 1.65, y + 0.08, 5.2, 0.66, { color: K.text, fontSize: 14, valign: "middle" });
		T(s, b, MX + 6.9, y + 0.08, CW - 7.1, 0.66, { fontSize: 13.5, color: K.muted, valign: "middle" });
	});
	M(s, "scheduling groups, read live for every process:", MX, 6.05, 4.3, 0.34, { valign: "middle", fontSize: 11, color: K.text });
	let gx = MX + 4.4;
	["top-app", "foreground", "background"].forEach((g) => { pill(s, gx, 6.05, 0.11 * g.length + 0.45, 0.34, g, K.blue, { fs: 11 }); gx += 0.11 * g.length + 0.57; });
}

// =============================================================================================
// 14. One swipe, end to end
// =============================================================================================
section("End to end and evidence");
{
	const s = slide({ label: "One swipe, end to end", kicker: "how the phone runs on Windows",
		title: "One swipe: from the touchpad to the phone, and back as a picture",
		chip: MEASURED,
		say: "This is how the phone runs on Windows, following one swipe through thirteen steps. Two fingers move on the touchpad. Windows calls the hook on its own thread, which queues the event. The swipe thread writes one line into a pipe, the standard input of a child process. That carries it over the cable or Wi-Fi to the debugging daemon and into the agent, which injects a real touch. The app redraws. " +
			"On the way back the phone's hardware encoder compresses the screen, scrcpy's server sends it over a socket to the mirror process, and the graphics card decodes it into the window. Measured from touch to visible change: 75 milliseconds median on the cable, 84 over Wi-Fi.",
		ask: "The command path alone, laptop to injector and back, has a median of 2.3 to 7.1 milliseconds and a worst case of 32. The 95th percentiles are 83 milliseconds on the cable and 100 over Wi-Fi, 30 touches each. Four engine settings were tried on a direct Wi-Fi link and none lowered the median, so about 75 milliseconds is the floor of this pipeline with this measuring method, which itself steps in 8 milliseconds. Ordinary mouse clicks and keys travel through scrcpy's own control channel; the path shown is the two-finger swipe.",
		sources: "compat/devices.md: 'Two-finger touchpad swipe' (command path median 2.3-7.1 ms, worst 32 ms; touch to visible change median 75 ms, p95 83 ms, n=30); 'Wireless' (84 / 100 ms, n=30); 'Looking for delay to remove' (four settings, 'about 75 ms is the floor'). Laptop section for Direct3D 11 decoding and the H.264 hardware encoder.",
	});
	const lx0 = MX, lw = 7.35, px0 = 8.55, pw = RIGHT - px0;
	frame(s, lx0, 1.62, lw, 3.48);
	M(s, "LAPTOP", lx0 + 0.15, 1.68, 2, 0.22, { color: K.text, bold: true });
	frame(s, px0, 1.62, pw, 3.48, { line: K.blue });
	M(s, "PHONE", px0 + 0.15, 1.68, 2, 0.22, { color: K.text, bold: true });
	M(s, "USB or\nWi-Fi", lx0 + lw, 3.08, px0 - lx0 - lw, 0.5, { align: "center", fontSize: 10.5 });
	const y1 = 2.1, bh = 0.95, y2 = 3.85;
	let n = 0;
	const hop = (kind, x, y, w, a, b) => {
		(kind === "t" ? thread : kind === "p" ? proc : kind === "b" ? phoneBox : node)(s, x, y, w, bh, a, b, { fs: 12.5, sfs: 10.5 });
		step(s, ++n, x - 0.09, y - 0.13, 0.27);
	};
	hop("n", lx0 + 0.2, y1, 1.2, "touchpad", "two fingers");
	hop("t", lx0 + 1.95, y1, 1.55, "mouse-hook", "thread, highest");
	hop("t", lx0 + 4.1, y1, 1.6, "touchpad-swipe", "thread, sends");
	hop("p", lx0 + 6.05, y1, 1.15, "touch", "child process");
	hop("b", px0 + 0.2, y1, 0.8, "debug", "service");
	hop("b", px0 + 1.25, y1, 1.7, "agent", "injects, as shell user");
	hop("b", px0 + 3.2, y1, pw - 3.35, "app", "reacts");
	const mid = y1 + bh / 2;
	arrow(s, lx0 + 1.4, mid, lx0 + 1.95, mid); M(s, "hook", lx0 + 1.35, y1 + 0.16, 0.65, 0.2, { align: "center", fontSize: 9.5 });
	arrow(s, lx0 + 3.5, mid, lx0 + 4.1, mid); M(s, "queue", lx0 + 3.45, y1 + 0.16, 0.7, 0.2, { align: "center", fontSize: 9.5 });
	pipe(s, lx0 + 5.7, mid, lx0 + 6.05, mid); M(s, "pipe", lx0 + 5.55, y1 + 0.16, 0.65, 0.2, { align: "center", fontSize: 9.5, color: K.text });
	arrow(s, lx0 + 7.2, mid, px0 + 0.2, mid);
	arrow(s, px0 + 1.0, mid, px0 + 1.25, mid); arrow(s, px0 + 2.95, mid, px0 + 3.2, mid);
	hop("b", px0 + 3.2, y2, pw - 3.35, "screen", "drawn");
	hop("b", px0 + 1.5, y2, 1.45, "encoder", "H.264, hardware");
	hop("b", px0 + 0.2, y2, 1.05, "screen", "server");
	hop("p", lx0 + 5.5, y2, 1.7, "mirror", "child process");
	hop("n", lx0 + 3.0, y2, 1.9, "GPU decode", "Direct3D 11");
	hop("n", lx0 + 0.6, y2, 1.8, "phone window", "picture changes");
	const mid2 = y2 + bh / 2, ax = px0 + 3.2 + (pw - 3.35) / 2;
	arrow(s, ax, y1 + bh, ax, y2 - 0.14);
	arrow(s, px0 + 3.2, mid2, px0 + 2.95, mid2); arrow(s, px0 + 1.5, mid2, px0 + 1.25, mid2);
	sock(s, px0 + 0.2, mid2, lx0 + 7.2, mid2); M(s, "socket", lx0 + 7.2, y2 + 0.14, px0 + 0.2 - lx0 - 7.2, 0.2, { align: "center", fontSize: 9.5, color: K.text });
	arrow(s, lx0 + 5.5, mid2, lx0 + 4.9, mid2); arrow(s, lx0 + 3.0, mid2, lx0 + 2.4, mid2);
	big(s, "75 ms", "step 1 to step 13, median, by cable", MX, 5.25, 3.9, { size: 44, gap: 0.85, lfs: 13, lh: 0.3 });
	big(s, "84 ms", "the same over Wi-Fi", 4.75, 5.25, 3.4, { size: 44, gap: 0.85, lfs: 13, lh: 0.3 });
	big(s, "2.3 to 7.1 ms", "steps 1 to 6 and back, median", 8.55, 5.25, pw, { size: 44, gap: 0.85, lfs: 13, lh: 0.3 });
}

// =============================================================================================
// 15. Measured results
// =============================================================================================
{
	const s = slide({ label: "Measured results", kicker: "results",
		title: "Measured on the real phone, each with its condition",
		chip: ["one phone, one laptop", K.muted],
		say: "The results, each with its condition. 75 milliseconds from touch to visible change on the cable. 427 milliseconds from killing the mirror to a new process. About 1.2 seconds to the first frame. A 120 megabyte file sent over Wi-Fi with the SHA-256 equal on both sides. One and a half seconds from fingerprint to unlocked. About 6 percent of one phone core for the agent. All on one phone and one laptop; nothing else has been tested.",
		ask: "The 120 megabyte file took 64.4 seconds at 1.86 megabytes a second; an earlier attempt failed when the Wi-Fi connection dropped, was reported as not checked, and left nothing under the final name. The unlock figure is one real use of the quick path; the first two quick attempts fell back to the slower path.",
		sources: "compat/devices.md: touchpad section (75 / 83 ms); 31 December (427 ms); 29 December ('About 1.2 s on an idle machine'); file-sending section ('120 MB file: delivered in 64.4 s at 1.86 MB/s, SHA-256 equal'); lock-screen section ('unlocked confirmed 1.5 s after the fingerprint'); 30 December dashboard ('About 6% of one core').",
	});
	const tiles = [
		["75 ms", "touch to visible change", "median, cable, n = 30; p95 83 ms; Wi-Fi 84 ms"],
		["427 ms", "kill to a new mirror process", "window visible again in about 2 s"],
		["1.2 s", "open the phone to the first frame", "about; idle machine"],
		["120 MB", "file sent over Wi-Fi, SHA-256 equal", "64.4 s at 1.86 MB/s; checked on both sides"],
		["1.5 s", "fingerprint to phone unlocked", "quick path, one real use; a slower fallback exists"],
		["6%", "of one phone core used by the agent", "about; sampling every second"],
	];
	const tw = (CW - 0.5) / 3, th = 2.35;
	tiles.forEach(([v, a, b], i) => {
		const x = MX + (i % 3) * (tw + 0.25), y = 1.7 + Math.floor(i / 3) * (th + 0.22);
		panel(s, x, y, tw, th);
		T(s, v, x + 0.3, y + 0.2, tw - 0.6, 0.95, { fontSize: 54, bold: true, color: K.green });
		T(s, a, x + 0.3, y + 1.25, tw - 0.6, 0.35, { fontSize: 15, bold: true });
		T(s, b, x + 0.3, y + 1.65, tw - 0.6, 0.5, { fontSize: 12, color: K.muted });
	});
}

// =============================================================================================
// 16. The whole system in one window
// =============================================================================================
{
	const s = slide({ label: "The whole system in one window", kicker: "monitoring",
		title: "The whole system in one window: the OS monitor",
		chip: LIVE,
		say: "This is the monitor. Every panel is one of the ideas from this talk, read from the running system once a second. The phone's figures come from the agent; the laptop's come from the supervisor, from Windows and from the transfer engine.",
		ask: "The agent runs only while the monitor is open, so the phone pays nothing otherwise. Where the phone refuses a figure, the monitor says 'not readable here' and does not show a zero. The figures in this screenshot are those of the moment it was taken; they are not quoted as results.",
		sources: "Screenshot: the OS monitor in full view during a file transfer over Wi-Fi, 31 December (assets/app/01-home-live.png). compat/devices.md, 30 December 'dashboard' section, for what the agent reports.",
	});
	const res = annotate(s, "overview", { x: MX, y: 1.62, w: 8.6, h: 5.22 }, "Screenshot of the OS monitor dashboard");
	if (res.placeholder) chip(s, "planned key", K.amber, 9.4, 1.5, 1.4, { dash: "dash" });
	key(s, res, 9.4, res.placeholder ? 2.05 : 1.68, RIGHT - 9.4, { twoLine: true, rowH: 0.63, fs: 12 });
	SCRIPT[SCRIPT.length - 1].placeholder = res.placeholder;
}

// =============================================================================================
// 17, 18. Close-ups of the monitor
// =============================================================================================
[
	["closeup-1", "Close-up: the system map", "Close-up: every process, pipe and socket on one map",
		"The system map up close: the same architecture as the diagram earlier, but drawn by the running app. The parent, its children with their process IDs, the pipes with their byte counts, the link, and the phone side.",
		"Close-up of the system map panel"],
	["closeup-2", "Close-up: queue, buffers, pool, locks", "Close-up: the file queue, the buffers, the pool and the locks",
		"And the file path up close: the ready queue and the last thirty seconds on the link, the bounded buffers, the pool of 29 blocks, and the two ranked locks.",
		"Close-up of the scheduler, synchronisation, memory and deadlock panels"],
].forEach(([id, label, title, say, alt]) => {
	const s = slide({ label, kicker: "monitoring", title, chip: LIVE, say,
		ask: "The figures in this screenshot are those of the moment it was taken; they are not quoted as results.",
		sources: "A crop of assets/app/01-home-live.png (the OS monitor during a file transfer over Wi-Fi, 31 December); crop and callouts in screenshots.json ('" + id + "').",
	});
	const res = annotate(s, id, { x: MX, y: 1.65, w: 8.6, h: 5.1 }, alt);
	if (res.placeholder) chip(s, "planned key", K.amber, 9.4, 1.55, 1.4, { dash: "dash" });
	key(s, res, 9.4, res.placeholder ? 2.05 : 1.75, RIGHT - 9.4, { twoLine: true, rowH: 0.78, fs: 12.5 });
	SCRIPT[SCRIPT.length - 1].placeholder = res.placeholder;
});

// =============================================================================================
// 19. Limits and next steps
// =============================================================================================
{
	const s = slide({ label: "Limits and what comes next", kicker: "limits",
		say: "The limits. One phone and one laptop tested. USB debugging must be enabled once on the phone, and after a phone restart the cable is needed once more. Files go laptop to phone only. Calls through the laptop are work in progress and off by default. " +
			"Three things are labelled for what they are: deadlock detection is a demonstration, the policy comparison is a simulation, the block cache is replay only. Next: a second phone and computer, files in the other direction, notifications, and calls.",
		ask: "Calls: both directions were clear in one real call, but echo is not solved and the test laptop's sound driver offers no echo cancellation. The PIN pad, banking apps and paid video show black because Android hides them from every capture.",
		sources: "docs/COMPATIBILITY.md sections 1 and 3; compat/devices.md ('Calls through the laptop: parked', 'CallsThroughLaptop is off by default'; 'Not tested' lists); DEVELOPMENT_PLAN.md section 0.",
	});
	const colW = 7.0;
	M(s, "limits", MX, 1.75, 3, 0.22, { color: K.red });
	[["tested", "One phone and one laptop. Nothing else."], ["set-up", "USB debugging is switched on once on the phone."],
		["wireless", "After a phone restart, the cable is needed once more."], ["files", "From the laptop to the phone only."],
		["calls", "Unfinished and switched off. Echo is not solved."], ["capture", "The PIN pad and banking apps show black."]].forEach(([k, t], i) => {
		const y = 2.1 + i * 0.68;
		panel(s, MX, y, colW, 0.56, { line: K.red });
		M(s, k, MX + 0.2, y, 1.1, 0.56, { color: K.red, valign: "middle", fontSize: 12 });
		T(s, t, MX + 1.4, y, colW - 1.55, 0.56, { fontSize: 14.5, valign: "middle" });
	});
	const rx = 8.3;
	M(s, "next", rx, 1.75, 3, 0.22, { color: K.acc });
	["A second phone and a second laptop", "Files from the phone to the laptop", "Phone notifications on the laptop", "Calls through the laptop"].forEach((t, i) => {
		const y = 2.1 + i * 0.68;
		step(s, i + 1, rx, y + 0.11, 0.34);
		T(s, t, rx + 0.55, y, RIGHT - rx - 0.55, 0.56, { fontSize: 14.5, valign: "middle" });
	});
}

// =============================================================================================
// 20. Demonstration and close
// =============================================================================================
{
	const s = slide({ label: "Demonstration and close", kicker: "demonstration",
		title: "Live demonstration: six things to make happen on screen",
		say: "Now the demonstration. Open the phone and swipe. End the mirror process and read out the exit code, the delay and the recovery time. Send one large and two small files and watch a small one overtake. Watch a reader block on a full buffer. Provoke a deadlock with ordering off, then on. Finish on the monitor. A phone session, run as a small operating system. Thank you.",
		ask: "If the phone is not available, PhoneFusion.exe --os-preview runs the same views with stand-in processes and files sent to a temporary folder; a banner on screen says it is a preview.",
		sources: "OsTour.cs (the app's own guided tour); README.md for --os-preview.",
	});
	const steps = [
		["Open the phone", "Click, type, two-finger swipe.", "processes, pipes"],
		["End the mirror process", "Exit code, delay, recovery time.", "process management"],
		["Send 1 large, 2 small files", "A small file overtakes.", "CPU scheduling"],
		["Watch the buffers", "\"Reader blocked\"; the pool stays in bounds.", "bounded buffer, memory"],
		["Provoke a deadlock", "Off: cycle found. On: refused.", "deadlock"],
		["Open the monitor", "Cores, memory, scheduling groups.", "kernel interface"],
	];
	const tw = (CW - 0.5) / 3, th = 1.72;
	steps.forEach(([a, b, c], i) => {
		const x = MX + (i % 3) * (tw + 0.25), y = 2.1 + Math.floor(i / 3) * (th + 0.3);
		panel(s, x, y, tw, th);
		step(s, i + 1, x + 0.22, y + 0.22, 0.38);
		T(s, a, x + 0.8, y + 0.2, tw - 1.0, 0.42, { fontSize: 16, bold: true, valign: "middle" });
		T(s, b, x + 0.25, y + 0.8, tw - 0.5, 0.45, { fontSize: 13, color: K.muted });
		M(s, c, x + 0.25, y + 1.34, tw - 0.5, 0.22, { color: K.acc, fontSize: 10.5 });
		if (i % 3 < 2) arrow(s, x + tw, y + th / 2, x + tw + 0.25, y + th / 2);
	});
}

// =============================================================================================
// Backup slides
// =============================================================================================
section("Backup");
{
	const s = slide({ backup: true, label: "Backup: compatibility", kicker: "backup  ·  compatibility",
		title: "Compatibility: tested, expected, and known not to work",
		say: "For questions about other phones or computers. Tested means run on real hardware by this project: one Motorola phone on Android 15 and one Windows 11 laptop. " +
			"Expected means there is a stated reason and nobody has tried it: Windows 10, other Android versions from 8 up, with fewer features on older ones. Some makers need extra switches in developer options. " +
			"Not working: iPhones, 32-bit Windows, a second phone at the same time, and using a phone that has never had USB debugging enabled.",
		sources: "docs/COMPATIBILITY.md sections 1 to 4.",
	});
	const cols = [
		["tested", K.green, "solid", ["One phone\nAndroid 15", "One laptop\nWindows 11, 16 GB of memory", "Screen viewer: open source, unmodified", "By cable and over Wi-Fi"]],
		["expected, not tested", K.amber, "dash", ["Windows 10 (build 19041 or later), 64-bit", "Other phones on Android 13 to 16", "Android 8 to 12, with fewer features", "Some makers need extra developer switches"]],
		["not working", K.red, "solid", ["iPhone, iPad", "32-bit Windows; Windows 8.1 and older", "Two phones at the same time", "A phone that never had USB debugging enabled"]],
	];
	const cw = (CW - 0.5) / 3;
	cols.forEach(([tag, col, dash, items], i) => {
		const x = MX + i * (cw + 0.25);
		panel(s, x, 1.7, cw, 4.8, { line: col, dash });
		chip(s, tag, col, x + 0.25, 1.9, 0.105 * tag.length + 0.4, { dash });
		items.forEach((t, j) => T(s, t, x + 0.25, 2.5 + j * 0.95, cw - 0.5, 0.8, { fontSize: 14.5 }));
	});
}
{
	const s = slide({ backup: true, label: "Backup: the wireless link", kicker: "backup  ·  the wireless link",
		title: "Wireless: one cable connection, then the session moves to Wi-Fi by itself",
		chip: MEASURED,
		say: "For questions about wireless. The first time the phone is seen on the cable, it is asked to accept debugging connections over the network, its address is read and the laptop connects. The address is remembered and retried, so later the phone connects with no cable. " +
			"While Wi-Fi is up, the cable connection to the same phone is hidden from the rest of the program, so plugging in to charge disturbs nothing. If Wi-Fi drops while the cable is in, the session moves back. " +
			"Measured: touch to visible change 84 milliseconds median over Wi-Fi against 75 on the cable. On a direct link through the phone's hotspot the command round trip was 5.5 milliseconds median, 7.9 at the 95th percentile. Pulling the cable mid-session: the session continued after about one second. " +
			"The limit: the phone forgets the setting when it restarts, so the cable is needed once again.",
		sources: "WirelessLink.cs (the four steps and the limit). compat/devices.md 'Wireless' (84 / 100 ms; command round trip median 5-7 ms) and 'Direct link through the phone's hotspot' (5.5 / 7.9 / 75 ms; 'found the phone on its hotspot address in about 6 s'; 'session continued after about 1 s').",
	});
	const steps = [["Cable, once", "The phone is asked to accept debugging over the network; its address is read."], ["Remembered", "The laptop keeps trying that address by itself. No cable, nothing to press."],
		["One connection", "While Wi-Fi is up, the cable connection to the same phone is hidden."], ["Fallback", "If Wi-Fi drops while the cable is in, the session moves to the cable."]];
	const sw = (CW - 0.75) / 4;
	steps.forEach(([a, b], i) => {
		const x = MX + i * (sw + 0.25);
		panel(s, x, 1.75, sw, 2.05);
		step(s, i + 1, x + 0.2, 1.92, 0.38);
		T(s, a, x + 0.75, 1.9, sw - 0.9, 0.42, { fontSize: 15, bold: true, valign: "middle" });
		T(s, b, x + 0.2, 2.48, sw - 0.4, 1.2, { fontSize: 12.5, color: K.muted });
		if (i < 3) arrow(s, x + sw, 2.77, x + sw + 0.25, 2.77);
	});
	[["84 ms", "touch to visible change over Wi-Fi, median (cable: 75 ms)"], ["5.5 ms", "command round trip on a direct hotspot link, median (p95 7.9 ms)"],
		["about 1 s", "to continue after the cable was pulled out mid-session"], ["about 6 s", "to find the phone on its hotspot when started with no cable"]]
		.forEach(([v, l], i) => big(s, v, l, MX + i * (sw + 0.25), 4.1, sw, { size: 36, gap: 0.72, lfs: 12.5, lh: 0.7 }));
	T(s, "Limit: the phone forgets the network setting when it restarts, so the cable is needed once more. An unapproved computer gets a prompt on the phone, not access.", MX, 5.95, CW, 0.6, { fontSize: 13, color: K.muted });
}
{
	const s = slide({ backup: true, label: "Backup: fingerprint unlock", kicker: "backup  ·  fingerprint unlock",
		title: "Fingerprint unlock: the laptop's reader releases the saved PIN",
		chip: MEASURED,
		say: "For questions about unlocking. Biometrics never leave a device's secure hardware, so the phone's fingerprint cannot be forwarded. What a laptop can do is type the PIN. " +
			"The PIN is stored encrypted, and the key only exists after Windows Hello has checked a fingerprint on the laptop. Then one injected swipe brings up the PIN pad, the digits are typed by the injector, and the phone unlocks. " +
			"Measured in a real use of the quick path: half a second from the fingerprint to the PIN typed, one and a half seconds to unlocked. The older path took 2.6 and 6.7 seconds. The quick path failed twice at first for a reason not found, so the fallback remains. " +
			"While the PIN pad is up the window shows black: Android hides that screen from every capture.",
		sources: "compat/devices.md 'Lock screen: black picture and slow unlock' (pad within 120 ms; digits 300 ms after the swipe, 3 of 3 runs; 0.5 s and 1.5 s; old path 2.6 s, 6.7 s and one failure; first two quick attempts did not open the phone). PhoneLock.cs, PinVault.cs.",
	});
	const steps = [["Click on the locked phone", "in the laptop window"], ["Windows Hello", "fingerprint check on the laptop"], ["Key derived", "PIN decrypted in memory"],
		["Swipe injected", "PIN pad up within 120 ms"], ["Digits typed", "300 ms after the swipe"], ["Unlocked", "confirmed by reading the lock state"]];
	const sw = (CW - 5 * 0.3) / 6;
	steps.forEach(([a, b], i) => {
		const x = MX + i * (sw + 0.3);
		(i < 3 ? node : phoneBox)(s, x, 1.85, sw, 1.25, a, b, { fs: 13, sfs: 11 });
		step(s, i + 1, x - 0.1, 1.72);
		if (i < 5) arrow(s, x + sw, 2.47, x + sw + 0.3, 2.47);
	});
	M(s, "laptop", MX, 3.2, 3 * sw + 0.6, 0.22, { align: "center", color: K.text });
	M(s, "phone, through the touch injector", MX + 3 * (sw + 0.3), 3.2, 3 * sw + 0.6, 0.22, { align: "center", color: K.blue });
	big(s, "0.5 s", "fingerprint accepted to PIN typed", MX, 3.85, 3.4, { size: 40, gap: 0.8, lfs: 13, lh: 0.3 });
	big(s, "1.5 s", "fingerprint accepted to unlocked, one real use", 4.4, 3.85, 3.8, { size: 40, gap: 0.8, lfs: 13, lh: 0.3 });
	big(s, "2.6 s, 6.7 s", "the older path, same evening; kept as the fallback", 8.6, 3.85, 4.1, { size: 40, gap: 0.8, lfs: 13, lh: 0.3, color: K.text });
	T(s, "The quick path failed on its first two attempts, cause not found; the slower path is kept as a fallback.", MX, 5.55, CW, 0.5, { fontSize: 13, color: K.muted });
}
{
	const s = slide({ backup: true, label: "Backup: tests and topics not used", kicker: "backup  ·  verification",
		title: "How it is checked, and which OS topics are not used",
		say: "For questions about testing and about what is missing. The repository has 208 test methods for the laptop side and 19 for the phone-side code; that is a count of the source, so run the suite before the talk if you want to quote a pass count. " +
			"Two checks keep the claims honest: every source file named for a concept must exist, and no concept marked as in use may point at code the running app never calls. The scheduler's replay is also checked against schedules worked by hand. " +
			"Not used at all: the Banker's algorithm, first, best and worst fit, and disk scheduling. Written and tested but not connected: the readers-writer lock and the block cache.",
		sources: "Test counts: [Fact]/[Theory] attributes counted in desktop/PhoneFusion.Tests (208) and the test annotations in the Android test sources (19) on 31 December 2026; the suite was not run for this deck. OsCatalogue.cs (the honesty checks, the replay check, the not-used list).",
	});
	const cw = (CW - 0.4) / 2;
	panel(s, MX, 1.7, cw, 4.95);
	T(s, "Checks", MX + 0.3, 1.85, cw - 0.6, 0.3, { fontSize: 16, bold: true });
	big(s, "208", "test methods, laptop side", MX + 0.3, 2.25, 2.6, { size: 40, gap: 0.8, lfs: 12.5, lh: 0.3, color: K.text });
	big(s, "19", "test methods, phone-side code", MX + 3.0, 2.25, 2.6, { size: 40, gap: 0.8, lfs: 12.5, lh: 0.3, color: K.text });
	M(s, "counted in the source; run the suite to quote a pass count", MX + 0.3, 3.48, cw - 0.6, 0.22, { fontSize: 10 });
	["Every file named for a concept must exist.", "No concept marked \"in use\" may point at code the app never calls.",
		"The replay must reproduce schedules worked by hand: same averages, order and switch counts.", "Every file sent is compared by SHA-256 before it gets its final name."]
		.forEach((t, i) => T(s, t, MX + 0.3, 3.9 + i * 0.64, cw - 0.6, 0.6, { fontSize: 13 }));
	const rx = MX + cw + 0.4;
	T(s, "Topics not used, and why", rx, 1.75, cw, 0.3, { fontSize: 16, bold: true });
	[["not used", K.muted, "solid", "Banker's algorithm", "needs each thread's maximum claim in advance"], ["not used", K.muted, "solid", "First, best and worst fit", "one block size: nothing to fit"],
		["not used", K.muted, "solid", "Disk scheduling", "nothing here orders disk requests"], ["not connected", K.amber, "dash", "Readers-writer lock", "written and tested; device pairing is not connected"],
		["replay only", K.amber, "dash", "Page replacement (FIFO, LRU, Clock)", "block cache with no feature using it"]].forEach(([tag, col, dash, a, b], i) => {
		const y = 2.2 + i * 0.86;
		panel(s, rx, y, cw, 0.74);
		chip(s, tag, col, rx + 0.18, y + 0.22, 1.5, { dash });
		T(s, a, rx + 1.85, y + 0.07, cw - 2.0, 0.3, { fontSize: 13.5, bold: true });
		T(s, b, rx + 1.85, y + 0.38, cw - 2.0, 0.3, { fontSize: 11.5, color: K.muted });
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
	m.slide.addNotes(ph + "Point: " + m.point + (m.more.length ? "\n\nAlso say: " + m.more.join(" ") : "") + "\n\nIf asked: " + m.ask + (m.sources ? "\n\nSources: " + m.sources : ""));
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
		out += `If asked: ${m.ask}\n\n`;
		if (m.sources) out += `Sources: ${m.sources}\n\n`;
	});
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
