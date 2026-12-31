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
	"The gap and the idea": ["The gap, and the idea", "A Mac shows an iPhone in a window; PhoneFusion does it for Android by acting like an operating system.",
		["Windows has nothing built in that works with any Android phone.", "A phone session is many processes and threads; PhoneFusion does these six things for them."]],
	"Architecture": ["Architecture", "One parent process starts five kinds of child process and reaches the phone through them.",
		["Teal boxes are processes, violet are threads, blue is the phone.", "Solid arrows are pipes; the dashed one is a socket."]],
	"Process management": ["Process management", "Every child is created, watched, and restarted if it dies.",
		["Follow the six numbered states.", "Below is the app's own record: a new process 427 milliseconds after the kill."]],
	"Communication and threads": ["Communication and threads", "Processes talk through pipes with a heartbeat, and threads share a buffer where the producer waits when it is full.",
		["Six seconds of silence closes the link, then it tries again.", "The buffer is built by hand, as a monitor and with semaphores."]],
	"CPU scheduling": ["CPU scheduling", "Each file is a process on the link, and a small file overtakes a large one.",
		["Follow callouts one to four on the chart.", "Waiting, turnaround and response time are measured for every file."],
		"Policy comparison: live runs cannot be compared fairly because the Wi-Fi link changes speed (3.0 megabytes a second in one run, 6.7 in the next), so the app replays the recorded arrivals and sizes under all seven policies. For three equal files sent with Round Robin, measured average waiting was 1.06 seconds and the simulation gave 1.02; first come first served, shortest job first, shortest remaining time first and longest job first gave 0.57; priority with ageing 1.11; longest remaining time first 1.13. Round Robin answers first but everyone waits longer. The stated rule is lowest average wait, then fewest context switches. For a mixed workload of five files the simulation gave shortest remaining time first 1.67 seconds against 2.86 for first come first served, 41 percent less. These comparison figures are simulated on the recorded workload, apart from the one measured row."],
	"Deadlock and memory": ["Deadlock and memory", "Locks are always taken in the same order, and a fixed pool of buffers keeps memory flat.",
		["On the left nothing was refused and no cycle was found during real transfers.", "The amber box is a demonstration with the order switched off.", "On the right, at most 21 of 29 buffers were ever in use."]],
	"One swipe, end to end": ["One swipe, end to end", "One swipe passes through thirteen steps and shows on screen about 75 milliseconds later.",
		["Steps one to seven carry the touch to the phone.", "Steps eight to thirteen bring the picture back."],
		"Protection and the kernel interface: the agent on the phone is not an installed app. The debugging shell starts it with app_process, so it runs as the shell user, and the kernel decides access by that identity. It may read /proc/stat, /proc/meminfo and each process's files under /proc, so the monitor shows load per core, memory, and each process's priority, nice value and scheduling group (top-app, foreground, background). The kernel refuses the pressure files even to the shell user, and the monitor says 'not readable here' and shows no zero. Forced low-latency Wi-Fi commands need root and were refused. The agent itself costs about 6 percent of one phone core at one sample a second. On the laptop the saved PIN is encrypted with AES-256-GCM; the key is derived from a Windows Hello signature and is never stored, so whoever can pass Windows Hello on this account can recover the PIN."],
	"The whole system in one window": ["The live monitor", "The monitor shows the whole system live, and every panel is one idea from this talk.",
		["Point at the eight numbered panels.", "The figures are those of the moment the picture was taken."]],
	"Results, limits, demonstration": ["Results, limits, and the demonstration", "These are the measured results and the limits; now the live demonstration.",
		["Everything was measured on one phone and one laptop.", "The five steps each show one operating-system idea."]],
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
	meta.ask = meta.say + (meta.ask ? " " + meta.ask : "") + (talk[3] ? " " + talk[3] : "");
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
section("The talk");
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
// 2. The gap and the idea
// =============================================================================================
{
	const s = slide({ label: "The gap and the idea", kicker: "the problem and the idea",
		say: "On a Mac, your iPhone appears in a window with nothing to set up. For Android and Windows there is no built-in equivalent that works with any phone on any PC. Microsoft's Phone Link mirrors the screen only on selected phone models. The open tool scrcpy mirrors any phone, but it is a bare command-line viewer. So mirroring is possible; what is missing is the layer around it. PhoneFusion uses scrcpy unmodified for the picture and builds that layer on top: supervision, wireless set-up, fingerprint unlock, touchpad swipes, a scheduled file queue and a live monitor. The main idea: a phone session is not one program. It is a small system of cooperating processes and threads: the mirroring engine, the debug bridge, a touch injector, a statistics agent, one process per file. PhoneFusion does for them what an operating system does for its processes. It creates them, keeps them alive, lets them communicate, schedules their work, guards their shared state, and bounds their memory. The app is one window on the desktop with five pages: Home, Send files, OS monitor, Connection and Settings; the phone's screen opens in its own window. After one cable connection the session moves to Wi-Fi by itself.",
		sources: "README.md and OsTour.Problem (the worded problem statement); OsCatalogue.cs (the concepts and the mechanism for each); docs/COMPATIBILITY.md section 1.",
	});
	const cw = (CW - 0.4) / 2;
	[["Mac + iPhone", "The phone appears in a window. Nothing to set up.", "built in", K.green, "solid"],
		["Windows + Android", "Nothing built in that works with any phone.", "missing", K.red, "dash"]].forEach(([k, text, tag, color, dash], i) => {
		const x = MX + i * (cw + 0.4), y = 1.72;
		panel(s, x, y, cw, 1.5, { line: color, dash });
		T(s, k, x + 0.25, y + 0.12, 2.8, 0.4, { fontSize: 18, bold: true });
		T(s, text, x + 0.25, y + 0.6, 2.6, 0.8, { fontSize: 12.5, color: K.muted });
		laptop(s, x + 3.0, y + 0.35, 1.05);
		phoneShape(s, x + 5.1, y + 0.3, 0.85, { line: K.muted });
		arrow(s, x + 4.25, y + 0.78, x + 5.0, y + 0.78, { color, dash, both: true, w: 2 });
		M(s, tag, x + 4.1, y + 0.42, 1.05, 0.22, { align: "center", fontSize: 10, color, bold: true });
	});
	M(s, "the idea: a phone session is many processes and threads, and something has to manage them", MX, 3.45, CW, 0.22, { color: K.text });
	panel(s, MX, 3.8, 3.7, 2.6, { fill: K.panel2, line: K.acc, lw: 2 });
	T(s, "PhoneFusion", MX, 4.25, 3.7, 0.55, { fontSize: 28, bold: true, align: "center" });
	T(s, "acts as the operating system\nof the phone session", MX, 4.95, 3.7, 0.8, { fontSize: 14.5, color: K.muted, align: "center" });
	const roles = [["Creates processes", "suspended, in one job object"], ["Keeps them alive", "exit codes, restarts"], ["Connects them", "pipes and a heartbeat"],
		["Schedules work", "seven policies"], ["Guards shared state", "locks in ranked order"], ["Bounds memory", "a fixed pool of buffers"]];
	const gx = 4.6, gw = (RIGHT - gx - 0.4) / 3;
	roles.forEach(([a, b], i) => {
		const x = gx + (i % 3) * (gw + 0.2), y = 3.8 + Math.floor(i / 3) * 1.4;
		panel(s, x, y, gw, 1.2);
		step(s, i + 1, x + 0.18, y + 0.2, 0.36);
		T(s, a, x + 0.66, y + 0.14, gw - 0.75, 0.48, { fontSize: 14.5, bold: true, valign: "middle" });
		T(s, b, x + 0.2, y + 0.72, gw - 0.35, 0.35, { fontSize: 11.5, color: K.muted });
	});
	M(s, "the screen picture itself comes from an open-source viewer, used unmodified", MX, 6.52, CW, 0.22, { fontSize: 10.5 });
}

// =============================================================================================
// 3. Architecture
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
// 4. Process management
// =============================================================================================
{
	const s = slide({ label: "Process management", kicker: "process management",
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
// 5. Communication and threads
// =============================================================================================
{
	const s = slide({ label: "Communication and threads", kicker: "communication and synchronisation",
		chip: MEASURED,
		say: "Every child's standard output is an anonymous pipe, read on its own thread, because a read that waits must not hold up anything else. The touch injector and the file processes also get a pipe as standard input. The control link is a socket with a heartbeat every 2 seconds; 6 seconds of silence closes it, and it reconnects after 1, 2, 4 and 8 seconds, then every 15. Sending a file uses producer and consumer threads joined by bounded buffers of two chunks: a reader thread, a hash thread and a send stage. When a buffer is full the producer blocks; that is back-pressure. The bounded buffer is built by hand twice, as a monitor (a mutex with condition variables) and with two counting semaphores and a mutex; either can be chosen while the app runs and carries the real file data. Over three measured runs 518 chunks went through the buffers and a producer blocked 328 times. A second pair makes the opposite choice: Windows makes the pointer wait while the mouse hook answers, so the hook has its own thread at the highest priority that only decides and queues, and a second thread does the slow sending; that queue is allowed to grow, because blocking the producer would freeze the laptop's pointer. Mutual exclusion: three threads write to the touch injector's pipe under one lock, a whole line at a time. A finding about pipes: on Windows, raw bytes through the shell of the debug bridge (adb shell) are altered. Input ends at the first byte 1A hexadecimal, and a byte is added after every line feed on output. A loop test found it: 320,000 samples sent, 322,156 returned, 319,943 different; sent as Base64 text lines, all 320,000 came back identical. Files use adb exec-in, checked with a file holding every byte value and by SHA-256.",
		sources: "compat/devices.md: file-sending section ('518 chunks', 'blocked 328 times'); 'Call audio: the crackling found by a loop test'; 'input stopped after 11 bytes, at the first 0x1A'; 'Handshake in 49 ms'. ControlConnection.cs and OsCatalogue ('liveness', 'threads', 'locks', 'bounded-buffer') for 2 s, 6 s, the reconnect delays and the two constructions.",
	});
	// Left: pipes and the heartbeat
	M(s, "between processes: pipes, and a heartbeat", MX, 1.72, 5.5, 0.22, { color: K.text });
	proc(s, MX, 2.1, 1.6, 1.35, "PhoneFusion", "parent", { fs: 14, sfs: 11 });
	proc(s, 4.1, 2.1, 1.6, 1.35, "child", "one of five kinds", { fs: 14, sfs: 11 });
	pipe(s, 4.1, 2.5, 2.2, 2.5, { w: 2 });
	M(s, "pipe: child's output", 2.2, 2.22, 1.9, 0.22, { align: "center", color: K.text, fontSize: 9.5 });
	pipe(s, 2.2, 3.05, 4.1, 3.05, { w: 2 });
	M(s, "pipe: child's input", 2.2, 3.12, 1.9, 0.22, { align: "center", color: K.text, fontSize: 9.5 });
	pill(s, MX, 3.7, 2.7, 0.38, "one reader thread per pipe", K.thr, { fs: 10.5 });
	const ax = MX + 0.13, sc = 0.335, ay = 5.3, tx = (t) => ax + t * sc;
	arrow(s, ax, ay, tx(14.6), ay, { head: false, color: K.line, w: 1 });
	[0, 2, 4].forEach((t) => {
		s.addShape(pres.ShapeType.ellipse, { x: tx(t) - 0.12, y: ay - 0.12, w: 0.24, h: 0.24, fill: { color: K.green }, line: { color: K.green, width: 0 } });
		M(s, t + " s", tx(t) - 0.3, ay + 0.2, 0.6, 0.22, { align: "center", fontSize: 10.5 });
	});
	T(s, "heartbeats", tx(0) - 0.12, ay - 0.7, 1.3, 0.3, { fontSize: 13, color: K.green });
	s.addShape(pres.ShapeType.rect, { x: tx(4) + 0.17, y: ay - 0.06, w: tx(10) - tx(4) - 0.28, h: 0.12, fill: { color: K.red }, line: { color: K.red, width: 0 } });
	T(s, "6 seconds of silence", tx(4) + 0.17, ay - 0.7, 2.1, 0.3, { fontSize: 13, color: K.red });
	s.addShape(pres.ShapeType.rect, { x: tx(10) - 0.08, y: ay - 0.2, w: 0.16, h: 0.4, fill: { color: K.red }, line: { color: K.red, width: 0 } });
	M(s, "closed", tx(10) - 0.4, ay + 0.28, 0.8, 0.22, { align: "center", fontSize: 10.5, color: K.red });
	[11, 13].forEach((t) => s.addShape(pres.ShapeType.ellipse, { x: tx(t) - 0.1, y: ay - 0.1, w: 0.2, h: 0.2, fill: { color: K.bg }, line: { color: K.text, width: 1.5 } }));
	M(s, "tries again", tx(11) - 0.15, ay - 0.62, 1.3, 0.22, { fontSize: 10.5, color: K.text });
	M(s, "the control link is a socket: silence means failure", MX, 6.05, 5.5, 0.22, { fontSize: 10.5 });
	arrow(s, 6.3, 1.75, 6.3, 6.4, { head: false, color: K.line, w: 1 });
	// Right: two threads and a bounded buffer
	const rx = 6.7;
	M(s, "between threads: a bounded buffer", rx, 1.72, 5.8, 0.22, { color: K.text });
	const y = 2.25, h = 1.05;
	thread(s, rx, y, 1.9, h, "reader thread", "BLOCKED: buffer full", { fs: 13.5, sfs: 11, line: K.red, subColor: K.red });
	[0, 1].forEach((i) => panel(s, rx + 2.3 + i * 0.44, y + 0.25, 0.36, 0.55, { fill: K.blue, line: K.blue, r: 0.1 }));
	thread(s, rx + 3.55, y, 1.45, h, "hash thread", "takes one out", { fs: 13.5, sfs: 11 });
	proc(s, rx + 5.0 + 0.3, y, RIGHT - rx - 5.3, h, "file", "child", { fs: 13.5, sfs: 11 });
	arrow(s, rx + 1.9, y + h / 2, rx + 2.25, y + h / 2);
	arrow(s, rx + 3.2, y + h / 2, rx + 3.55, y + h / 2);
	pipe(s, rx + 5.0, y + h / 2, rx + 5.3, y + h / 2);
	M(s, "producer", rx, y + h + 0.08, 1.9, 0.22, { align: "center", fontSize: 10.5, color: K.text });
	M(s, "full buffer", rx + 2.0, y + h + 0.08, 1.5, 0.22, { align: "center", fontSize: 10.5, color: K.text });
	M(s, "consumer", rx + 3.55, y + h + 0.08, 1.45, 0.22, { align: "center", fontSize: 10.5, color: K.text });
	T(s, "The producer waits while the buffer is full.", rx, 3.95, 5.9, 0.4, { fontSize: 15, bold: true, valign: "middle" });
	pill(s, rx, 4.55, 2.3, 0.4, "built as a monitor", K.line, { fs: 10.5 });
	pill(s, rx + 2.45, 4.55, 2.6, 0.4, "built with semaphores", K.line, { fs: 10.5 });
	big(s, "328", "times a producer had to wait, over 518 chunks in three runs", rx, 5.2, 5.9, { size: 40, gap: 0.8, lfs: 13, lh: 0.4 });
}

// =============================================================================================
// 6. CPU scheduling
// =============================================================================================
{
	const s = slide({ label: "CPU scheduling", kicker: "CPU scheduling",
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
// 7. Deadlock and memory
// =============================================================================================
{
	const s = slide({ label: "Deadlock and memory", kicker: "deadlock and memory management",
		chip: MEASURED,
		say: "Deadlock. Sending files shares two things between threads, the transfer table and the phone's folder, each behind a lock. Deadlock needs four conditions at once: mutual exclusion, hold and wait, no pre-emption and circular wait. Circular wait is removed: every lock has a rank, and the lock manager refuses any request that is not in rising rank. That is prevention, and it is in force in the product. During real transfers nothing was refused and no cycle was found; in that session the two locks were taken 336 and 10 times. Since the product cannot deadlock, detection and recovery are a demonstration, labelled as one: two real threads take the locks in opposite orders with ordering switched off. The manager keeps the wait-for graph and checks it before a thread waits. In the recorded demonstration run the cycle was found at 2.61 milliseconds, the victim released its lock and backed off 30 milliseconds, and both threads had finished at 35.39 milliseconds. The Banker's algorithm is not used, because it needs every thread's maximum claim in advance. Memory. All chunk memory comes from one pool: 29 buffers of 256 kibibytes, about 7 megabytes, created once and reused. Equal blocks leave no holes, the idea behind paging. Why 29: four files in progress, each with two buffers of two chunks and one chunk in each of three stages, plus one. In three measured runs at most 21 were in use and no request waited. Sending a 120 megabyte file left the working set at about 200 megabytes, the same as before. Not used: first, best and worst fit, since one block size needs no fitting. Page replacement (FIFO, LRU, Clock) exists only as a tested block cache with no feature using it: replay only.",
		sources: "LockManager.cs; OsCatalogue 'deadlock', 'memory', 'cache'. Live counters (336 and 10, refused 0, cycles 0): the Deadlock view during the 31 December session. Demonstration times (2.61 ms, 30 ms, 35.39 ms): a recorded demonstration run in the app's offline preview, laptop only. compat/devices.md file-sending section ('at most 21 of the 29 pool blocks'; 'no rent ever waited'; '120 MB ... working set stayed at about 200 MB'). SendEngine.cs for 29 and 256 KiB.",
	});
	// Left: deadlock
	M(s, "deadlock: locks are taken in one order only", MX, 1.72, 6.5, 0.22, { color: K.text });
	node(s, MX + 0.2, 2.15, 2.3, 0.85, "transfer table", "lock, rank 10", { fs: 14, sfs: 11, subMono: true });
	node(s, MX + 3.9, 2.15, 2.3, 0.85, "phone folder", "lock, rank 20", { fs: 14, sfs: 11, subMono: true });
	arrow(s, MX + 2.5, 2.4, MX + 3.9, 2.4, { color: K.green, w: 2 });
	M(s, "allowed", MX + 2.5, 2.14, 1.4, 0.2, { align: "center", color: K.green, fontSize: 10 });
	arrow(s, MX + 3.9, 2.76, MX + 2.5, 2.76, { color: K.red, w: 2, dash: "dash" });
	M(s, "refused", MX + 2.5, 2.8, 1.4, 0.2, { align: "center", color: K.red, fontSize: 10 });
	big(s, "0", "requests refused, in real transfers", MX + 0.2, 3.3, 3.0, { size: 44, gap: 0.85, lfs: 13, lh: 0.4 });
	big(s, "0", "cycles found, in real transfers", MX + 3.6, 3.3, 3.0, { size: 44, gap: 0.85, lfs: 13, lh: 0.4 });
	frame(s, MX, 5.0, 6.6, 1.75, { line: K.amber, dash: "dash" });
	chip(s, "demonstration", K.amber, MX + 0.2, 5.13, 1.65, { dash: "dash" });
	M(s, "with the order switched off", MX + 2.0, 5.13, 4.4, 0.3, { valign: "middle", color: K.text, fontSize: 10.5 });
	[["2.61 ms", "cycle found"], ["+30 ms", "one thread gives way"], ["35.39 ms", "both finished"]].forEach(([a, b], i) => {
		const x = MX + 0.2 + i * 2.1;
		pill(s, x, 5.62, 1.95, 0.36, a, K.amber, { color: K.amber });
		M(s, b, x, 6.03, 1.95, 0.22, { align: "center", fontSize: 10, color: K.text });
		if (i < 2) arrow(s, x + 1.95, 5.8, x + 2.1, 5.8, { head: false, color: K.amber });
	});
	arrow(s, 7.55, 1.75, 7.55, 6.7, { head: false, color: K.line, w: 1 });
	// Right: memory
	const rx = 7.95;
	M(s, "memory: one pool of 29 equal buffers", rx, 1.72, 4.8, 0.22, { color: K.text });
	const sq = 0.38, sg = 0.09;
	for (let i = 0; i < 29; i++) {
		const x = rx + (i % 10) * (sq + sg), yy = 2.15 + Math.floor(i / 10) * (sq + sg), used = i < 21;
		s.addShape(pres.ShapeType.roundRect, { x, y: yy, w: sq, h: sq, rectRadius: 0.05, fill: { color: used ? K.green : K.bg }, line: { color: used ? K.green : K.line, width: 1.25 } });
	}
	big(s, "21 of 29", "buffers in use at the busiest moment", rx, 3.75, 4.7, { size: 40, gap: 0.8, lfs: 13, lh: 0.4 });
	big(s, "about 200 MB", "memory in use before and while sending a 120 MB file: unchanged", rx, 5.2, 4.7, { size: 34, gap: 0.72, lfs: 13, lh: 0.6 });
}

// =============================================================================================
// 8. One swipe, end to end
// =============================================================================================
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
// 9. The live monitor
// =============================================================================================
{
	const s = slide({ label: "The whole system in one window", kicker: "monitoring",
		title: "The whole system in one window: the OS monitor",
		chip: LIVE,
		say: "This is the monitor. Every panel is one of the ideas from this talk, read from the running system once a second. The phone's figures come from the agent; the laptop's come from the supervisor, from Windows and from the transfer engine.",
		ask: "The picture is the monitor with its tab row cropped off. The agent runs only while the monitor is open, so the phone pays nothing otherwise. Where the phone refuses a figure, the monitor says 'not readable here' and does not show a zero. The figures in this screenshot are those of the moment it was taken; they are not quoted as results.",
		sources: "Screenshot: the OS monitor in full view during a file transfer over Wi-Fi, 31 December (assets/app/01-home-live.png). compat/devices.md, 30 December 'dashboard' section, for what the agent reports.",
	});
	const res = annotate(s, "overview", { x: MX, y: 1.62, w: 8.6, h: 5.22 }, "Screenshot of the OS monitor dashboard");
	if (res.placeholder) chip(s, "planned key", K.amber, 9.4, 1.5, 1.4, { dash: "dash" });
	key(s, res, 9.4, res.placeholder ? 2.05 : 1.68, RIGHT - 9.4, { twoLine: true, rowH: 0.63, fs: 12 });
	SCRIPT[SCRIPT.length - 1].placeholder = res.placeholder;
}

// =============================================================================================
// 10. Results, limits, demonstration
// =============================================================================================
{
	const s = slide({ label: "Results, limits, demonstration", kicker: "results and demonstration",
		chip: ["one phone, one laptop", K.muted],
		say: "The results, each with its condition. 75 milliseconds from touch to visible change on the cable, median of 30 touches, 83 at the 95th percentile; 84 over Wi-Fi. 427 milliseconds from killing the mirror process to a new one running; the window is visible again in about 2 seconds. A 120 megabyte file sent over Wi-Fi in 64.4 seconds at 1.86 megabytes a second, with the SHA-256 equal on both sides. One and a half seconds from the fingerprint being accepted to the phone confirmed unlocked, in one real use of the quick path; a slower fallback exists. Also measured: about 1.2 seconds from opening the phone to the first frame on an idle machine, and about 6 percent of one phone core for the agent. The limits: tested on one phone (Android 15) and one laptop (Windows 11) only. USB debugging must be switched on once on the phone, and after a phone restart the cable is needed once more. Files go from the laptop to the phone only. Calls through the laptop are unfinished and switched off; echo is not solved. The PIN pad and banking apps show black, because Android hides them from capture. Three things are labelled for what they are: deadlock detection is a demonstration, the policy comparison is a simulation on the recorded workload, and the block cache is replay only. Next: a second phone and a second laptop, files from the phone to the laptop, notifications, and calls. If the phone is not available for the demonstration, PhoneFusion.exe --os-preview runs the same views with stand-in processes, and a banner on screen says so.",
		sources: "compat/devices.md: touchpad section (75 / 83 ms); 'Wireless' (84 ms); 31 December (427 ms); file-sending section ('120 MB file: delivered in 64.4 s at 1.86 MB/s, SHA-256 equal'); lock-screen section ('unlocked confirmed 1.5 s after the fingerprint'); 29 December ('About 1.2 s'); 30 December ('About 6% of one core'). docs/COMPATIBILITY.md sections 1 and 3. OsTour.cs and README.md for the demonstration and --os-preview.",
	});
	const tiles = [["75 ms", "from a touch to the change on screen"], ["427 ms", "from a kill to a new process"], ["120 MB", "file sent over Wi-Fi, checksum equal"], ["1.5 s", "from fingerprint to phone unlocked"]];
	const tw = (CW - 0.6) / 4;
	tiles.forEach(([v, a], i) => {
		const x = MX + i * (tw + 0.2);
		panel(s, x, 1.72, tw, 1.5);
		T(s, v, x + 0.22, 1.8, tw - 0.4, 0.75, { fontSize: 38, bold: true, color: K.green });
		T(s, a, x + 0.22, 2.62, tw - 0.4, 0.5, { fontSize: 12.5, color: K.muted });
	});
	panel(s, MX, 3.42, CW, 0.52, { line: K.red });
	M(s, "limits", MX + 0.2, 3.42, 0.9, 0.52, { color: K.red, valign: "middle", fontSize: 12 });
	T(s, "Tested on one phone and one laptop.   Files go from the laptop to the phone only.   Calls are unfinished.", MX + 1.15, 3.42, CW - 1.3, 0.52, { fontSize: 13.5, valign: "middle" });
	M(s, "live demonstration", MX, 4.15, 4, 0.22, { color: K.text });
	const steps = [["Open the phone and swipe", "processes, pipes"], ["End a process, watch it return", "process management"], ["Send 1 large file\nand 2 small ones", "CPU scheduling"],
		["Provoke a deadlock: order off, then on", "deadlock"], ["Finish on the monitor", "everything, live"]];
	const sw = (CW - 0.8) / 5;
	steps.forEach(([a, b], i) => {
		const x = MX + i * (sw + 0.2), y = 4.5;
		panel(s, x, y, sw, 2.2);
		step(s, i + 1, x + 0.2, y + 0.2, 0.38);
		T(s, a, x + 0.2, y + 0.75, sw - 0.4, 0.8, { fontSize: 15, bold: true });
		M(s, b, x + 0.2, y + 1.75, sw - 0.4, 0.25, { color: K.acc, fontSize: 10.5 });
		if (i < 4) arrow(s, x + sw, y + 1.1, x + sw + 0.2, y + 1.1);
	});
}

// =============================================================================================
// Backup slides
// =============================================================================================
section("Backup");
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
