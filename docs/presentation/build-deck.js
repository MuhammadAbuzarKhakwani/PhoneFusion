// Builds PhoneFusion-OS-presentation.pptx and speaker-script.md from the content in this file.
//
//   npm install            (once, in this folder: installs pptxgenjs)
//   node build-deck.js     (writes the .pptx and the speaker script beside this file)
//   powershell -ExecutionPolicy Bypass -File build.ps1   (the same, plus a PDF through PowerPoint)
//
// Every figure on a slide comes from compat/devices.md or from a screenshot of the running app; the
// speaker script lists the source of each. Nothing here reads the application's code or the phone.
//
// The dashboard slide: put the final screenshot (PNG or JPEG) in assets/dashboard/ and run this again.
// With that folder empty the slide carries a marked placeholder.

const fs = require("fs");
const path = require("path");
const pptxgen = require("pptxgenjs");

const HERE = __dirname;
const ASSETS = path.join(HERE, "assets");
const OUT = path.join(HERE, "PhoneFusion-OS-presentation.pptx");
const SCRIPT_OUT = path.join(HERE, "speaker-script.md");

// ---------------------------------------------------------------------------------------------
// Visual system: one dark "console" palette, two typefaces, one status chip per slide.
// ---------------------------------------------------------------------------------------------
const K = {
	bg: "0A1020", panel: "121B2E", panel2: "1A2640", line: "2F4061",
	text: "E8EEF8", muted: "A3B3CB",
	acc: "2FD3C2", blue: "6AA5FF", amber: "F4B740", red: "F47983", green: "6FDB93",
	white: "FFFFFF",
};
const THEME = {
	name: "PhoneFusion Console",
	colors: { dk1: K.bg, lt1: K.text, dk2: K.panel, lt2: K.muted, accent1: K.acc, accent2: K.blue, accent3: K.amber,
		accent4: K.red, accent5: K.green, accent6: K.line, hlink: K.blue, folHlink: K.muted },
};
const BODY = "Calibri";
const MONO = "Consolas";
const W = 13.333, H = 7.5, MX = 0.6;
const CW = W - 2 * MX; // content width

const pres = new pptxgen();
pres.layout = "LAYOUT_WIDE";
pres.author = "PhoneFusion";
pres.company = "PhoneFusion";
pres.title = "PhoneFusion: an Android phone on a Windows laptop, explained as an operating system";
pres.subject = "Operating systems project presentation";
pres.theme = { headFontFace: BODY, bodyFontFace: BODY };

pres.defineSlideMaster({
	title: "TITLE",
	background: { color: K.bg },
	objects: [],
});
pres.defineSlideMaster({
	title: "CONTENT",
	background: { color: K.bg },
	objects: [
		{ placeholder: { options: { name: "title", type: "title", x: MX, y: 0.74, w: CW, h: 0.95, fontFace: BODY, fontSize: 28, bold: true,
			color: K.text, align: "left", valign: "top", margin: 0 }, text: "" } },
		{ text: { text: "PhoneFusion", options: { x: MX, y: 7.03, w: 3, h: 0.25, margin: 0, fontFace: MONO, fontSize: 10, color: K.muted } } },
	],
	slideNumber: { x: 12.03, y: 7.03, w: 0.7, h: 0.25, fontFace: MONO, fontSize: 10, color: K.muted, align: "right" },
});

// ---------------------------------------------------------------------------------------------
// Drawing helpers
// ---------------------------------------------------------------------------------------------
function T(s, text, x, y, w, h, o = {}) {
	s.addText(text, Object.assign({ x, y, w, h, margin: 0, isTextBox: true, fontFace: BODY, fontSize: 14, color: K.text, valign: "top", align: "left" }, o));
}
function M(s, text, x, y, w, h, o = {}) {
	T(s, text, x, y, w, h, Object.assign({ fontFace: MONO, fontSize: 11, color: K.muted }, o));
}
function panel(s, x, y, w, h, o = {}) {
	s.addShape(pres.ShapeType.roundRect, { x, y, w, h, rectRadius: o.r === undefined ? 0.07 : o.r,
		fill: { color: o.fill || K.panel }, line: { color: o.line || K.line, width: o.lw || 1, dashType: o.dash || "solid" } });
}
function frame(s, x, y, w, h, o = {}) { // outline only
	s.addShape(pres.ShapeType.roundRect, { x, y, w, h, rectRadius: o.r === undefined ? 0.07 : o.r,
		fill: { color: K.bg, transparency: 100 }, line: { color: o.line || K.line, width: o.lw || 1, dashType: o.dash || "solid" } });
}
// A labelled box: bold title, optional smaller second line.
function node(s, x, y, w, h, title, sub, o = {}) {
	panel(s, x, y, w, h, o);
	const runs = [{ text: title, options: { bold: true, fontSize: o.fs || 13, color: o.color || K.text, breakLine: !!sub } }];
	if (sub) runs.push({ text: sub, options: { fontSize: o.sfs || 10.5, color: o.subColor || K.muted, fontFace: o.subMono ? MONO : BODY } });
	s.addText(runs, { x, y, w, h, margin: 0.05, isTextBox: true, fontFace: BODY, align: o.align || "center", valign: "middle" });
}
function arrow(s, x1, y1, x2, y2, o = {}) {
	s.addShape(pres.ShapeType.line, { x: Math.min(x1, x2), y: Math.min(y1, y2), w: Math.abs(x2 - x1), h: Math.abs(y2 - y1),
		flipH: x2 < x1, flipV: y2 < y1,
		line: { color: o.color || K.muted, width: o.w || 1.5, dashType: o.dash || "solid",
			endArrowType: o.head === false ? "none" : "triangle", beginArrowType: o.both ? "triangle" : "none" } });
}
function chip(s, label, color, x, y, w) {
	const cw = w || Math.max(1.1, 0.105 * label.length + 0.3);
	const cx = x === undefined ? W - MX - cw : x;
	const cy = y === undefined ? 0.36 : y;
	s.addShape(pres.ShapeType.roundRect, { x: cx, y: cy, w: cw, h: 0.3, rectRadius: 0.15, fill: { color: K.bg }, line: { color, width: 1 } });
	s.addText(label, { x: cx, y: cy, w: cw, h: 0.3, margin: 0, isTextBox: true, fontFace: MONO, fontSize: 10.5, bold: true, color, align: "center", valign: "middle" });
	return cw;
}
function dot(s, n, x, y, color) { // numbered circle
	s.addShape(pres.ShapeType.ellipse, { x, y, w: 0.42, h: 0.42, fill: { color: K.bg }, line: { color: color || K.acc, width: 1.25 } });
	s.addText(String(n), { x, y, w: 0.42, h: 0.42, margin: 0, isTextBox: true, fontFace: MONO, fontSize: 13, bold: true, color: color || K.acc, align: "center", valign: "middle" });
}
function big(s, value, label, x, y, w, o = {}) {
	T(s, value, x, y, w, 0.8, { fontSize: o.size || 40, bold: true, color: o.color || K.acc, fontFace: BODY });
	T(s, label, x, y + (o.gap || 0.78), w, o.lh || 0.7, { fontSize: o.lfs || 13, color: K.muted });
}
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
// Places an image inside a box, keeping its proportions, centred.
function fit(s, file, x, y, w, h, alt) {
	const d = imageSize(file) || { w: 16, h: 9 };
	const r = Math.min(w / d.w, h / d.h);
	const iw = d.w * r, ih = d.h * r;
	s.addImage({ path: file, x: x + (w - iw) / 2, y: y + (h - ih) / 2, w: iw, h: ih, altText: alt || "Screenshot of the running app" });
	return { x: x + (w - iw) / 2, y: y + (h - ih) / 2, w: iw, h: ih };
}

// ---------------------------------------------------------------------------------------------
// Slide bookkeeping: every slide records its notes, timing and sources for the speaker script.
// ---------------------------------------------------------------------------------------------
const SCRIPT = [];
const WPM = 145; // speaking rate the timings assume
let currentSection = null;
function section(title) { pres.addSection({ title }); currentSection = title; }
function slide(meta) {
	const s = pres.addSlide({ masterName: meta.master || "CONTENT", sectionTitle: currentSection });
	if (!meta.master) {
		s.addText(meta.title, { placeholder: "title" });
		M(s, meta.kicker, MX, 0.38, 8, 0.28, { color: K.acc, fontSize: 12 });
		if (meta.chip) chip(s, meta.chip[0], meta.chip[1]);
	}
	if (meta.seconds > 0) meta.seconds = Math.max(15, Math.round((meta.say.split(/\s+/).length / WPM) * 60 / 5) * 5);
	s.addNotes(meta.say + (meta.ask ? "\n\nIf asked: " + meta.ask : "") + (meta.sources ? "\n\nSources: " + meta.sources : ""));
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
	const s = slide({ master: "TITLE", label: "Title", seconds: 20, title: "PhoneFusion",
		say: "This is PhoneFusion. It lets me use an Android phone from a Windows laptop, in a window, with the mouse, keyboard and touchpad. " +
			"I will present it from the operating-system point of view: which processes and threads run, how they talk, how their work is scheduled, and what was measured.",
	});
	M(s, "operating systems  ·  semester project", MX, 1.55, 7, 0.3, { color: K.acc, fontSize: 13 });
	T(s, "PhoneFusion", MX, 2.0, 7.2, 1.2, { fontSize: 66, bold: true });
	T(s, "An Android phone on a Windows laptop, explained as an operating system", MX, 3.3, 6.6, 1.0, { fontSize: 24, color: K.text });
	T(s, "[Presenter name]   ·   [Course and section]   ·   [Date]", MX, 5.05, 7, 0.4, { fontSize: 16, color: K.muted });
	M(s, "edit the line above before presenting", MX, 5.5, 7, 0.3, { fontSize: 10.5, color: K.muted });

	// Schematic: a laptop screen with the phone in a window, and the phone itself.
	const lx = 8.0, ly = 1.75;
	panel(s, lx, ly, 4.5, 3.0, { fill: K.panel, r: 0.06 });
	panel(s, lx - 0.25, ly + 3.06, 5.0, 0.14, { fill: K.line, line: K.line, r: 0.5 });
	panel(s, lx + 0.35, ly + 0.3, 1.25, 2.4, { fill: K.panel2, line: K.acc, lw: 1.25, r: 0.05 });
	M(s, "phone window", lx + 0.35, ly + 0.36, 1.25, 0.22, { align: "center", fontSize: 9, color: K.acc });
	for (let r = 0; r < 3; r++) for (let c = 0; c < 3; c++)
		panel(s, lx + 0.5 + c * 0.34, ly + 0.8 + r * 0.42, 0.24, 0.24, { fill: K.line, line: K.line, r: 0.25 });
	panel(s, lx + 1.95, ly + 0.3, 2.2, 1.1, { fill: K.panel2, r: 0.05 });
	M(s, "processes", lx + 2.05, ly + 0.36, 2, 0.22, { fontSize: 9 });
	[1.6, 1.1, 1.9, 0.8].forEach((w, i) => panel(s, lx + 2.05, ly + 0.66 + i * 0.17, w, 0.08, { fill: i === 2 ? K.acc : K.line, line: i === 2 ? K.acc : K.line, r: 0.5 }));
	panel(s, lx + 1.95, ly + 1.6, 2.2, 1.1, { fill: K.panel2, r: 0.05 });
	M(s, "scheduling", lx + 2.05, ly + 1.66, 2, 0.22, { fontSize: 9 });
	[[0, 0.7, K.blue], [0.7, 0.25, K.amber], [0.95, 0.4, K.green], [1.35, 0.65, K.blue]].forEach(([dx, w, c]) =>
		panel(s, lx + 2.05 + dx, ly + 2.05, w - 0.03, 0.3, { fill: c, line: c, r: 0.1 }));
	// the phone
	panel(s, 10.2, 5.35, 0.8, 1.5, { fill: K.panel, line: K.blue, lw: 1.25, r: 0.12 });
	arrow(s, 10.6, 5.35, 10.6, 4.98, { color: K.blue, both: true });
	M(s, "USB or Wi-Fi", 10.85, 5.02, 1.6, 0.25, { color: K.blue, fontSize: 10.5 });
	M(s, "Android phone", 11.15, 5.95, 1.6, 0.25, { fontSize: 10.5 });
	M(s, "Windows laptop", 8.0, 5.02, 1.8, 0.25, { fontSize: 10.5 });
}

// =============================================================================================
// 2. The gap
// =============================================================================================
{
	const s = slide({ label: "The gap", seconds: 35, kicker: "the problem",
		title: "An iPhone simply appears on a Mac. Android on Windows has no built-in equivalent",
		say: "On a Mac, your iPhone appears in a window with nothing to set up. For Android and Windows there is no built-in equivalent that works with any phone on any PC. " +
			"Microsoft's Phone Link mirrors the screen only on selected phone models. The open tool scrcpy mirrors any phone, but it is a bare command-line viewer. " +
			"So mirroring is possible. What is missing is the layer around it, and that layer is what I built. I use scrcpy unmodified for the picture and say so.",
		sources: "README.md and OsTour.Problem (the worded problem statement).",
	});
	const cards = [
		["Mac + iPhone", "iPhone Mirroring", "Part of the system. The phone appears in a window with nothing to set up.", "built in", K.green],
		["Windows + Android", "Phone Link", "Microsoft's tool. Mirrors the phone screen only on selected phone models.", "selected models only", K.amber],
		["Windows + Android", "scrcpy", "Open source. Mirrors any Android phone, but it is a bare command-line viewer.", "viewer only", K.amber],
	];
	const cw = 3.84, gap = 0.305;
	cards.forEach(([k, name, text, tag, color], i) => {
		const x = MX + i * (cw + gap);
		panel(s, x, 2.05, cw, 2.85);
		M(s, k, x + 0.3, 2.3, cw - 0.6, 0.28, { fontSize: 12 });
		T(s, name, x + 0.3, 2.62, cw - 0.6, 0.5, { fontSize: 26, bold: true });
		T(s, text, x + 0.3, 3.25, cw - 0.6, 1.0, { fontSize: 15, color: K.muted });
		chip(s, tag, color, x + 0.3, 4.38);
	});
	panel(s, MX, 5.25, CW, 1.4, { fill: K.panel2, line: K.acc, lw: 1.25 });
	T(s, [
		{ text: "PhoneFusion builds the missing layer on top of an unmodified scrcpy.", options: { bold: true, breakLine: true } },
		{ text: "That layer is made of operating-system mechanisms, and it is the subject of this talk.", options: { color: K.muted } },
	], MX + 0.35, 5.25, CW - 0.7, 1.4, { fontSize: 19, valign: "middle" });
}

// =============================================================================================
// 3. What it does
// =============================================================================================
{
	const s = slide({ label: "What PhoneFusion does", seconds: 35, kicker: "the product",
		title: "What PhoneFusion does: the phone becomes a window on the laptop",
		chip: ["tested on one phone, one laptop", K.amber],
		say: "The phone's screen is a window on the desktop, controlled by mouse and keyboard. Two-finger touchpad swipes act as finger swipes on the phone. " +
			"After one cable connection the session moves to Wi-Fi by itself. The laptop's fingerprint reader unlocks the phone. Phone sound plays on the laptop. " +
			"Files dropped on the window are sent to the phone and checked by SHA-256. Picture, sound and basic input come from scrcpy. Everything else here is my layer.",
		sources: "docs/COMPATIBILITY.md section 1 (tested features); compat/devices.md (wireless, unlock, file sending sections).",
	});
	// Left: schematic
	const lx = MX + 0.15, ly = 2.05;
	panel(s, lx, ly, 4.1, 2.75, { r: 0.05 });
	panel(s, lx - 0.2, ly + 2.8, 4.5, 0.13, { fill: K.line, line: K.line, r: 0.5 });
	panel(s, lx + 1.35, ly + 0.22, 1.25, 2.32, { fill: K.panel2, line: K.acc, lw: 1.25, r: 0.05 });
	M(s, "phone", lx + 1.35, ly + 0.28, 1.25, 0.22, { align: "center", fontSize: 10, color: K.acc });
	for (let r = 0; r < 3; r++) for (let c = 0; c < 3; c++)
		panel(s, lx + 1.5 + c * 0.34, ly + 0.72 + r * 0.42, 0.24, 0.24, { fill: K.line, line: K.line, r: 0.25 });
	M(s, "mouse", lx + 0.15, ly + 0.5, 1.1, 0.22, { fontSize: 10.5 });
	M(s, "keyboard", lx + 0.15, ly + 0.85, 1.1, 0.22, { fontSize: 10.5 });
	M(s, "touchpad", lx + 0.15, ly + 1.2, 1.1, 0.22, { fontSize: 10.5 });
	M(s, "fingerprint", lx + 0.15, ly + 1.55, 1.1, 0.22, { fontSize: 10.5 });
	arrow(s, lx + 1.1, ly + 1.15, lx + 1.33, ly + 1.15, { color: K.acc });
	M(s, "sound", lx + 2.85, ly + 0.5, 1.1, 0.22, { fontSize: 10.5 });
	M(s, "picture", lx + 2.85, ly + 0.85, 1.1, 0.22, { fontSize: 10.5 });
	arrow(s, lx + 2.62, ly + 0.8, lx + 2.82, ly + 0.8, { color: K.blue });
	M(s, "files", lx + 2.85, ly + 1.55, 1.1, 0.22, { fontSize: 10.5 });
	arrow(s, lx + 2.82, ly + 1.67, lx + 2.62, ly + 1.67, { color: K.acc });
	panel(s, lx + 1.7, 5.3, 0.62, 1.2, { line: K.blue, lw: 1.25, r: 0.12 });
	arrow(s, lx + 2.0, 5.3, lx + 2.0, 5.0, { color: K.blue, both: true });
	M(s, "cable once, then Wi-Fi", lx + 2.45, 5.75, 2.2, 0.25, { fontSize: 10.5, color: K.blue });

	// Right: six features
	const tiles = [
		["Screen, mouse and keyboard", "The phone in a resizable window, by cable and over Wi-Fi."],
		["Touchpad swipes as finger swipes", "Two-finger movement becomes a finger drag on the phone."],
		["Wireless after one cable connection", "The session moves to Wi-Fi by itself and reconnects."],
		["Unlock with the laptop's fingerprint", "Windows Hello releases the saved PIN; PhoneFusion types it."],
		["Phone sound on the laptop", "Or left on the phone. Checked by ear, not by instrument."],
		["Send files to the phone", "Queued, scheduled, verified by SHA-256. Laptop to phone only."],
	];
	const tx = 5.45, tw = 3.54, tg = 0.2;
	tiles.forEach(([a, b], i) => {
		const x = tx + (i % 2) * (tw + tg), y = 2.05 + Math.floor(i / 2) * 1.22;
		panel(s, x, y, tw, 1.05);
		T(s, a, x + 0.2, y + 0.14, tw - 0.4, 0.3, { fontSize: 15, bold: true });
		T(s, b, x + 0.2, y + 0.48, tw - 0.4, 0.5, { fontSize: 12, color: K.muted });
	});
	T(s, [
		{ text: "From scrcpy 5.2, unmodified: ", options: { bold: true, color: K.blue } },
		{ text: "picture, sound, basic input.   ", options: { color: K.muted } },
		{ text: "PhoneFusion's own layer: ", options: { bold: true, color: K.acc } },
		{ text: "supervision, swipes, wireless set-up, unlock, dashboard, file sending.", options: { color: K.muted } },
	], tx, 5.85, 2 * tw + tg, 0.7, { fontSize: 14 });
}

// =============================================================================================
// 4. The main idea
// =============================================================================================
section("The system");
{
	const s = slide({ label: "The main idea", seconds: 40, kicker: "the main idea",
		title: "PhoneFusion plays the role of an operating system for the phone session",
		say: "This is the main idea. A phone session is not one program. It is a small system of cooperating processes and threads: the mirroring engine, the debugging tool, a touch injector, a statistics agent, one process per file. " +
			"PhoneFusion does for them what an operating system does for its processes. It creates them, keeps them alive, lets them communicate, schedules their work, guards their shared state, and bounds their memory. " +
			"The rest of the talk takes these six in order, each with what was built and what was measured.",
		sources: "OsCatalogue.cs (the concepts and the mechanism for each).",
	});
	T(s, "A phone session is not one program.", MX, 2.1, 4.3, 1.3, { fontSize: 30, bold: true });
	T(s, "It is a small system of cooperating processes and threads. PhoneFusion does for them what an operating system does for its processes.",
		MX, 3.55, 4.2, 1.8, { fontSize: 17, color: K.muted });
	const rows = [
		["Creates processes", "the supervisor starts every child, suspended, inside one job object"],
		["Keeps them alive", "waits on each, collects the exit code, restarts with back-off"],
		["Lets them communicate", "anonymous pipes; a framed control link with heartbeats"],
		["Schedules their work", "seven policies on the file queue; one chunk is the time slice"],
		["Guards shared state", "mutexes, bounded buffers, locks taken in ranked order"],
		["Bounds their memory", "a fixed pool of 29 equal buffers, whatever the file size"],
	];
	rows.forEach(([a, b], i) => {
		const y = 2.05 + i * 0.79;
		panel(s, 5.3, y, W - MX - 5.3, 0.66);
		dot(s, i + 1, 5.45, y + 0.12);
		T(s, a, 6.05, y, 2.6, 0.66, { fontSize: 16, bold: true, valign: "middle" });
		T(s, b, 8.6, y, 4.0, 0.66, { fontSize: 12.5, color: K.muted, valign: "middle" });
	});
}

// =============================================================================================
// 5. Architecture
// =============================================================================================
{
	const s = slide({ label: "Architecture", seconds: 60, kicker: "architecture",
		title: "One parent, its child processes, and the phone side they reach",
		chip: LIVE,
		say: "This is the whole system. On the left is the laptop. PhoneFusion is the parent process, with its own threads: the supervisor, a mouse-hook thread, a swipe worker, the scheduler's thread, and one reader thread per pipe. " +
			"It starts five kinds of child process, all inside one Windows job object: a private ADB server, the mirror, which is scrcpy unmodified, the touch injector's connection, the statistics agent's connection, and one process per file being sent. " +
			"Each child is joined to the parent by anonymous pipes. On the right is the phone. The debugging daemon carries everything. scrcpy's server captures the screen. My agent runs as the shell user and does two jobs: it injects touches, and it reads the kernel's files under /proc. " +
			"A small companion app holds the control link, a TCP connection with heartbeats.",
		sources: "SessionSupervisor.cs, ChildProcess.cs, PhoneSide.cs, PhoneTouch.cs, AdbFileSink.cs; OS live view 'Processes'.",
	});
	const top = 1.82, rowY = [2.5, 3.14, 3.78, 4.42, 5.06], rh = 0.52;
	// Laptop
	frame(s, MX, top, 8.0, 5.03);
	M(s, "LAPTOP  ·  Windows 11", MX + 0.2, top + 0.1, 4, 0.25, { color: K.text, fontSize: 11.5, bold: true });
	panel(s, 0.8, 2.3, 2.75, 3.28, { fill: K.panel2, line: K.acc, lw: 1.25 });
	T(s, "PhoneFusion.exe", 0.95, 2.4, 2.5, 0.32, { fontSize: 16, bold: true });
	M(s, "parent process", 0.95, 2.74, 2.5, 0.25, { color: K.acc });
	M(s, ["supervisor", "thread: mouse-hook", "thread: touchpad-swipe", "thread: transfer-link", "  (the file scheduler)", "1 reader thread per pipe", "1 waiter thread per child"]
		.map((t, i, a) => ({ text: t, options: { breakLine: i < a.length - 1 } })), 0.95, 3.15, 2.55, 2.3, { fontSize: 11.5, color: K.text, paraSpaceAfter: 5 });
	// Job object and children
	frame(s, 4.55, 2.12, 3.87, 3.6, { line: K.amber, dash: "dash" });
	M(s, "job object: kill on close", 4.7, 2.17, 3.5, 0.25, { color: K.amber });
	const kids = [
		["adb server", "private, own port", "stdout"],
		["mirror", "scrcpy 5.2, unmodified", "stdout"],
		["touch", "adb shell", "stdin+stdout"],
		["agent", "adb exec-out, binary", "stdout"],
		["file", "adb exec-in, one per file", "stdin"],
	];
	kids.forEach(([a, b, pipe], i) => {
		const y = rowY[i];
		panel(s, 4.7, y, 3.57, rh);
		T(s, a, 4.82, y, 1.2, rh, { fontSize: 13.5, bold: true, valign: "middle" });
		M(s, b, 5.85, y, 2.38, rh, { valign: "middle", fontSize: 10.5 });
		const both = pipe === "stdin+stdout";
		const toChild = pipe === "stdin";
		if (toChild) arrow(s, 3.55, y + rh / 2 + 0.07, 4.7, y + rh / 2 + 0.07, { color: K.acc });
		else arrow(s, 4.7, y + rh / 2 + 0.07, 3.55, y + rh / 2 + 0.07, { color: K.acc, both });
		M(s, pipe, 3.55, y + 0.02, 1.0, 0.22, { fontSize: 9.5, align: "center", color: K.acc });
	});
	// Link column
	M(s, "USB or\nWi-Fi", 8.62, top + 0.1, 0.76, 0.45, { align: "center", color: K.text, fontSize: 10.5 });
	// Phone
	frame(s, 9.4, top, W - MX - 9.4, 5.03);
	M(s, "PHONE  ·  Android 15", 9.55, top + 0.1, 3, 0.25, { color: K.text, fontSize: 11.5, bold: true });
	const phone = [
		["adbd", "debugging daemon"],
		["scrcpy server", "screen to H.264, sound"],
		["agent: touch injector", "app_process, shell user"],
		["agent: statistics", "shell user, reads /proc"],
		["Download/PhoneFusion", "temp name, SHA-256, rename"],
	];
	const px = 9.55, pw = W - MX - 9.4 - 0.3;
	phone.forEach(([a, b], i) => {
		const y = rowY[i];
		node(s, px, y, pw, rh, a, b, { fs: 12.5, sfs: 10, subMono: true, line: K.blue });
		arrow(s, 8.27, y + rh / 2, px, y + rh / 2, { color: K.muted, both: i !== 4, w: 1.25 });
	});
	node(s, px, 5.7, pw, rh, "companion app", "foreground service", { fs: 12.5, sfs: 10, subMono: true, line: K.blue });
	panel(s, px, 6.36, pw, 0.36, { fill: K.panel2, line: K.blue });
	M(s, "Linux kernel: /proc, scheduling groups", px, 6.36, pw, 0.36, { align: "center", valign: "middle", fontSize: 10, color: K.text });
	// Control link
	arrow(s, 2.17, 5.96, 2.17, 5.58, { color: K.blue });
	arrow(s, 2.17, 5.96, px, 5.96, { color: K.blue });
	M(s, "control link: TCP through an ADB forward, frames, heartbeat every 2 s", 2.35, 6.02, 6.2, 0.22, { color: K.blue, fontSize: 10 });
	// Legend
	const ly = 6.5;
	arrow(s, 0.8, ly + 0.1, 1.2, ly + 0.1, { color: K.acc, head: false });
	M(s, "anonymous pipe", 1.28, ly, 1.5, 0.22, { fontSize: 10 });
	arrow(s, 2.85, ly + 0.1, 3.25, ly + 0.1, { color: K.blue, head: false });
	M(s, "TCP socket", 3.33, ly, 1.1, 0.22, { fontSize: 10 });
	arrow(s, 4.45, ly + 0.1, 4.85, ly + 0.1, { color: K.muted, head: false });
	M(s, "carried by the ADB connection", 4.93, ly, 3.0, 0.22, { fontSize: 10 });
}

// =============================================================================================
// 6. Process management
// =============================================================================================
section("Operating-system mechanisms");
{
	const s = slide({ label: "Process management", seconds: 45, kicker: "1  ·  process management",
		title: "Every child is created suspended, watched, and restarted",
		chip: MEASURED,
		say: "Windows has no fork. A child is made with CreateProcess, and I create it suspended. Before it runs one instruction it goes into a job object, then it is resumed, so anything it starts is in the job too. The job is set to kill on close: if PhoneFusion exits or crashes, the kernel ends every child. No orphans. One thread waits on each child and collects its exit code. No zombies. After a failure the supervisor backs off, 250 milliseconds doubling to 4 seconds, and gives up after more than five failures in a minute. Measured: I ended the mirror. Its exit code was collected at 169 milliseconds and a new process was running at 427.",
		ask: "The window itself is visible again in about 2 seconds, because the engine then has to reach its first frame. Before a restart the supervisor waits until the phone is connected and authorised, so a pulled cable is a wait and is not counted as a failure. Killing the whole app with a live session left no engine or ADB process behind.",
		sources: "compat/devices.md, 31 December ('exit code 1 collected at 169 ms, delay 250 ms chosen, new process running at 427 ms'); 29 December ('1.5 to 2.3 s over three kills'; 'No engine or ADB process left behind'). RestartPolicy.cs for 250 ms, 4 s, five failures in 60 s.",
	});
	// Life cycle
	const y = 2.3, bw = 1.62, bh = 0.78, gap = 0.48;
	const st = [
		["created", "suspended", K.line], ["in the job", "object", K.amber], ["resumed", "", K.line],
		["running", "", K.green], ["exited", "code collected", K.line], ["back-off", "250 ms, doubling", K.amber],
	];
	const xs = st.map((_, i) => MX + i * (bw + gap));
	st.forEach(([a, b, c], i) => {
		node(s, xs[i], y, bw, bh, a, b, { fs: 14, sfs: 11, line: c, lw: c === K.line ? 1 : 1.5 });
		if (i > 0) arrow(s, xs[i - 1] + bw, y + bh / 2, xs[i], y + bh / 2);
	});
	const calls = ["CreateProcess", "AssignProcessToJobObject", "ResumeThread", "WaitForSingleObject", "GetExitCodeProcess", ""];
	calls.forEach((c, i) => { if (c) M(s, c, xs[i] - 0.22, y + bh + 0.06, bw + 0.44, 0.22, { fontSize: 9.5, align: "center" }); });
	// Return path over the top
	const ry = 1.98;
	arrow(s, xs[5] + bw / 2, y, xs[5] + bw / 2, ry, { head: false, color: K.acc });
	arrow(s, xs[5] + bw / 2, ry, xs[0] + bw / 2, ry, { head: false, color: K.acc });
	arrow(s, xs[0] + bw / 2, ry, xs[0] + bw / 2, y, { color: K.acc });
	M(s, "restart, once the phone is connected again", 4.2, ry - 0.25, 5, 0.22, { align: "center", color: K.acc, fontSize: 10.5 });
	// Branches from "exited"
	const ex = xs[4];
	arrow(s, ex + 0.4, y + bh + 0.3, ex + 0.4, 3.72, { head: false });
	arrow(s, ex + 0.4, 3.72, ex - 0.2, 3.72);
	node(s, ex - 0.2 - 1.9, 3.42, 1.9, 0.6, "stopped", "exit code 0: user closed it", { fs: 13, sfs: 10.5 });
	arrow(s, ex + 1.25, y + bh + 0.3, ex + 1.25, 3.72, { head: false, color: K.red });
	arrow(s, ex + 1.25, 3.72, ex + 1.85, 3.72, { color: K.red });
	node(s, ex + 1.85, 3.42, W - MX - ex - 1.85, 0.6, "crash loop: give up", "over 5 failures in 60 s", { fs: 13, sfs: 10.5, line: K.red, lw: 1.5 });

	// Measured recovery
	panel(s, MX, 4.4, 8.1, 2.35);
	T(s, "Measured: the mirror process ended on purpose", MX + 0.25, 4.5, 7.5, 0.3, { fontSize: 14, bold: true });
	const ax = MX + 0.55, aw = 6.9, ay = 5.62, ms = (v) => ax + (v / 450) * aw;
	arrow(s, ax, ay, ax + aw, ay, { head: false, color: K.line, w: 1 });
	s.addShape(pres.ShapeType.rect, { x: ms(0), y: ay - 0.09, w: ms(169) - ms(0), h: 0.18, fill: { color: K.red }, line: { color: K.red, width: 0 } });
	s.addShape(pres.ShapeType.rect, { x: ms(172), y: ay - 0.09, w: ms(422) - ms(172), h: 0.18, fill: { color: K.amber }, line: { color: K.amber, width: 0 } });
	s.addShape(pres.ShapeType.ellipse, { x: ms(427) - 0.11, y: ay - 0.11, w: 0.22, h: 0.22, fill: { color: K.green }, line: { color: K.green, width: 0 } });
	M(s, "0 ms", ms(0) - 0.3, ay - 0.5, 1.2, 0.22, { color: K.text, fontSize: 11.5 });
	M(s, "169 ms", ms(169) - 0.6, ay - 0.5, 1.2, 0.22, { color: K.text, fontSize: 11.5, align: "center" });
	M(s, "427 ms", ms(427) - 0.9, ay - 0.5, 1.2, 0.22, { color: K.text, fontSize: 11.5, align: "right" });
	T(s, "process ended", ms(0) - 0.3, ay + 0.2, 1.6, 0.5, { fontSize: 12, color: K.muted });
	T(s, "exit code 1 collected;\ndelay of 250 ms chosen", ms(169) - 1.2, ay + 0.2, 2.4, 0.5, { fontSize: 12, color: K.muted, align: "center" });
	T(s, "new process running", ms(427) - 1.5, ay + 0.2, 1.8, 0.5, { fontSize: 12, color: K.muted, align: "right" });
	big(s, "427 ms", "from the kill to a new running process", 9.1, 4.38, 3.6, { size: 44, gap: 0.82, lh: 0.3 });
	T(s, "The phone window is visible again in about 2 s (1.5 to 2.3 s over three kills).", 9.1, 5.55, 3.6, 0.55, { fontSize: 13, color: K.muted });
	T(s, "App killed with a live session: no engine or ADB process left behind.", 9.1, 6.2, 3.6, 0.55, { fontSize: 13, color: K.muted });
}

// =============================================================================================
// 7. Inter-process communication
// =============================================================================================
{
	const s = slide({ label: "Inter-process communication", seconds: 45, kicker: "2  ·  inter-process communication",
		title: "Pipes to every child, a control link with heartbeats, and one finding",
		chip: MEASURED,
		say: "Every child's standard output is an anonymous pipe, read on its own thread. The touch injector and the file processes also get a pipe as standard input. The control link is a TCP connection with framed messages: a heartbeat every 2 seconds, closed after 6 seconds of silence, then reconnected with growing delays. The finding on the right: on Windows, raw bytes through the debugging tool's shell are altered. Input ends at byte 1A hexadecimal, the old end-of-file character. On output, a byte is added after every line feed. I caught it with a loop test: 320,000 samples sent, 322,156 returned. As Base64 text lines, all 320,000 came back identical.",
		ask: "Files do not go through the shell. They use adb exec-in, which was checked first with a file holding every byte value plus runs of 1A, carriage return, line feed and zero, and with 3 megabytes of random bytes; SHA-256 matched in both cases. The handshake on the control link was measured at 49 milliseconds. A second pipe fault: a child once inherited another child's pipe end, so end-of-file never came; each child now inherits exactly its own two handles.",
		sources: "compat/devices.md: 'Call audio: the crackling found by a loop test' (320,000 / 322,156 / 319,943 / -6.9 dB / three runs of three); 'input stopped after 11 bytes, at the first 0x1A'; 'Handshake in 49 ms'; file-sending section (exec-in checked with every byte value, 17,084 bytes, and 3 MB random). ControlConnection.cs and OsCatalogue 'liveness' for 2 s, 6 s and the reconnect delays. Frame.cs for the header.",
	});
	// Left: channels
	T(s, "Channels", MX, 1.95, 5.6, 0.3, { fontSize: 16, bold: true });
	node(s, MX, 2.4, 1.6, 1.3, "PhoneFusion", "parent", { fs: 13.5, line: K.acc, lw: 1.25 });
	node(s, 4.6, 2.4, 1.6, 1.3, "child", "adb, scrcpy", { fs: 13.5 });
	arrow(s, 4.6, 2.78, 2.2, 2.78, { color: K.acc });
	M(s, "pipe: stdout + stderr", 2.2, 2.5, 2.4, 0.22, { align: "center", color: K.acc, fontSize: 10.5 });
	arrow(s, 2.2, 3.32, 4.6, 3.32, { color: K.acc });
	M(s, "pipe: stdin", 2.2, 3.38, 2.4, 0.22, { align: "center", color: K.acc, fontSize: 10.5 });
	T(s, "One reader thread per pipe. Each child inherits exactly its own two handles: an inherited extra handle once kept a pipe open, so end-of-file never came.",
		MX, 3.88, 5.6, 0.75, { fontSize: 12.5, color: K.muted });
	T(s, "Control link frame", MX, 4.78, 5.6, 0.3, { fontSize: 14, bold: true });
	const cells = [["length", "u32", 1.1], ["channel", "u8", 0.95], ["type", "u8", 0.75], ["sequence", "u32", 1.1], ["payload", "", 1.7]];
	let cx = MX;
	cells.forEach(([a, b, w]) => {
		panel(s, cx, 5.15, w - 0.05, 0.56, { r: 0.03, line: K.blue });
		s.addText([{ text: a, options: { color: K.text, breakLine: !!b } }].concat(b ? [{ text: b, options: { color: K.muted } }] : []),
			{ x: cx, y: 5.15, w: w - 0.05, h: 0.56, margin: 0, isTextBox: true, fontFace: MONO, fontSize: 10.5, align: "center", valign: "middle" });
		cx += w;
	});
	T(s, "Heartbeat every 2 s. Closed after 6 s of silence. Reconnects after 1, 2, 4 and 8 s, then every 15 s. Handshake measured at 49 ms.",
		MX, 5.88, 5.6, 0.8, { fontSize: 12.5, color: K.muted });

	// Right: the finding
	const fx = 6.75, fw = W - MX - fx;
	panel(s, fx, 1.95, fw, 4.8, { line: K.amber, lw: 1.25 });
	T(s, "Finding: \"adb shell\" alters raw bytes on Windows", fx + 0.3, 2.08, fw - 0.6, 0.35, { fontSize: 16, bold: true, color: K.amber });
	T(s, [{ text: "Input  ", options: { bold: true } }, { text: "ends at the first byte ", options: { color: K.muted } }, { text: "0x1A", options: { fontFace: MONO, color: K.text } }, { text: " (after 11 bytes of sound)", options: { color: K.muted } }],
		fx + 0.3, 2.58, fw - 0.6, 0.3, { fontSize: 14 });
	T(s, [{ text: "Output  ", options: { bold: true } }, { text: "one byte is inserted after every line-feed byte", options: { color: K.muted } }],
		fx + 0.3, 2.92, fw - 0.6, 0.3, { fontSize: 14 });
	M(s, "loop test: a known tone, 20 s at 16 kHz, to the phone and back", fx + 0.3, 3.42, fw - 0.6, 0.22, { color: K.text, fontSize: 10.5 });
	const bx = fx + 0.3, bmax = 3.2, by = 3.78;
	const bars = [
		["sent", 320000, "320,000 samples", K.line, K.text],
		["back, raw bytes", 322156, "322,156: 319,943 differ", K.red, K.red],
		["back, Base64 lines", 320000, "320,000: all identical", K.green, K.green],
	];
	bars.forEach(([lab, v, txt, col, tc], i) => {
		const y = by + i * 0.5;
		T(s, lab, bx, y, 1.6, 0.34, { fontSize: 12, color: K.muted, valign: "middle" });
		const w = bmax * (v / 322156) * 0.62;
		s.addShape(pres.ShapeType.rect, { x: bx + 1.65, y: y + 0.04, w, h: 0.26, fill: { color: col }, line: { color: col, width: 0 } });
		T(s, txt, bx + 1.65 + w + 0.12, y, 2.2, 0.34, { fontSize: 12, color: tc, valign: "middle", bold: true });
	});
	T(s, "Raw path: signal-to-noise -6.9 dB. This was the crackling heard in the first calls.", fx + 0.3, 5.3, fw - 0.6, 0.5, { fontSize: 12.5, color: K.muted });
	T(s, [{ text: "Fix  ", options: { bold: true, color: K.green } },
		{ text: "sound travels as Base64 text lines. Files use \"adb exec-in\", verified by SHA-256 with a file holding every byte value.", options: { color: K.text } }],
		fx + 0.3, 5.9, fw - 0.6, 0.75, { fontSize: 13.5 });
}

// =============================================================================================
// 8. Threads and synchronisation
// =============================================================================================
{
	const s = slide({ label: "Threads and synchronisation", seconds: 40, kicker: "3  ·  threads and synchronisation",
		title: "Producer-consumer twice: one queue may grow, one buffer must not",
		chip: LIVE,
		say: "Two producer-consumer pairs with opposite choices. Windows makes the pointer wait while the mouse hook answers, so the hook has its own thread at the highest priority. It only decides and queues; a second thread does the slow sending. That queue may grow, because blocking the producer would freeze the laptop's pointer. Sending a file is the opposite. Reader, hash and send stages are joined by bounded buffers of two chunks, and a full buffer blocks the producer. That is back-pressure. The buffer is built by hand twice, as a monitor and with semaphores. In three runs a producer blocked 328 times.",
		ask: "The monitor is a mutex with condition variables; the other construction is two counting semaphores and a mutex. Either can be chosen while the app runs and carries the real file data. Mutual exclusion elsewhere: three threads write to the touch injector's pipe, under one lock, a whole line at a time; a named mutex allows one copy of the app per user. A readers-writer lock is written and tested but not connected.",
		sources: "compat/devices.md file-sending section ('518 chunks', 'blocked 328 times'); OsCatalogue 'threads', 'locks', 'bounded-buffer'; ClickWatcher.cs and TouchpadSwipe.cs for thread names and priorities.",
	});
	// Band 1
	M(s, "touchpad: the producer must never wait", MX, 1.95, 7, 0.25, { color: K.acc, fontSize: 12 });
	const y1 = 2.3, h1 = 0.95;
	node(s, MX, y1, 2.1, h1, "Windows mouse hook", "called for every movement", { fs: 13.5, sfs: 11 });
	node(s, 3.2, y1, 2.6, h1, "thread: mouse-hook", "highest priority: decides, queues", { fs: 13.5, sfs: 11, line: K.acc, lw: 1.25 });
	node(s, 6.3, y1, 1.9, h1, "queue", "allowed to grow", { fs: 13.5, sfs: 11, line: K.amber, dash: "dash" });
	node(s, 8.7, y1, 2.6, h1, "thread: touchpad-swipe", "above normal: waits, sends", { fs: 13.5, sfs: 11, line: K.acc, lw: 1.25 });
	node(s, 11.8, y1, W - MX - 11.8, h1, "pipe", "to phone", { fs: 13.5, sfs: 11 });
	[[2.7, 3.2], [5.8, 6.3], [8.2, 8.7], [11.3, 11.8]].forEach(([a, b]) => arrow(s, a, y1 + h1 / 2, b, y1 + h1 / 2));
	// Band 2
	M(s, "sending a file: the producer must wait when the buffer is full", MX, 3.7, 9, 0.25, { color: K.acc, fontSize: 12 });
	const y2 = 4.05, h2 = 0.95;
	node(s, MX, y2, 2.3, h2, "thread: reader", "BLOCKED: buffer full", { fs: 13.5, sfs: 11.5, line: K.amber, lw: 1.5, subColor: K.amber });
	const slot = (x) => { [0, 1].forEach((i) => panel(s, x + i * 0.42, y2 + 0.22, 0.34, 0.5, { fill: K.blue, line: K.blue, r: 0.1 })); };
	slot(3.4);
	node(s, 4.75, y2, 2.1, h2, "thread: hash", "SHA-256 as it passes", { fs: 13.5, sfs: 11 });
	slot(7.35);
	node(s, 8.7, y2, 1.8, h2, "send stage", "", { fs: 13.5 });
	node(s, 11.0, y2, W - MX - 11.0, h2, "link thread", "to the file's process", { fs: 13.5, sfs: 11 });
	[[2.9, 3.4], [4.25, 4.75], [6.85, 7.35], [8.2, 8.7], [10.5, 11.0]].forEach(([a, b]) => arrow(s, a, y2 + h2 / 2, b, y2 + h2 / 2));
	M(s, "bounded buffer, 2 chunks", 2.65, y2 + h2 + 0.06, 2.35, 0.25, { align: "center", fontSize: 9.5 });
	M(s, "bounded buffer, 2 chunks", 6.6, y2 + h2 + 0.06, 2.35, 0.25, { align: "center", fontSize: 9.5 });
	// Bottom row
	const y3 = 5.65;
	panel(s, MX, y3, 5.9, 1.1);
	T(s, "Built by hand, two ways, selectable while running", MX + 0.25, y3 + 0.12, 5.4, 0.3, { fontSize: 13.5, bold: true });
	chip(s, "monitor: mutex + condition variables", K.blue, MX + 0.25, y3 + 0.58, 3.0);
	chip(s, "semaphores + mutex", K.blue, MX + 3.4, y3 + 0.58, 2.2);
	big(s, "328", "times a producer found its buffer full and blocked, over 518 chunks in three runs", 6.85, y3 - 0.05, 3.0, { size: 34, gap: 0.62, lfs: 11.5, lh: 0.6 });
	T(s, [{ text: "Mutual exclusion  ", options: { bold: true } },
		{ text: "three threads write to the touch injector's pipe: one lock, one whole line at a time.", options: { color: K.muted } }],
		10.05, y3 + 0.08, W - MX - 10.05, 1.0, { fontSize: 12.5 });
}

// =============================================================================================
// 9. CPU scheduling
// =============================================================================================
{
	const s = slide({ label: "CPU scheduling", seconds: 50, kicker: "4  ·  CPU scheduling",
		title: "Real CPU scheduling: the link is the processor, each file a process",
		chip: MEASURED,
		say: "One slow link carries every file, so which file goes next is a scheduling decision. The link is the processor, a file is a process, its size is the burst time, and one chunk of 256 kibibytes is the time slice. After every chunk the scheduler picks the next file under one of seven policies. This Gantt chart is a screenshot of a real run under shortest remaining time first. A 24 megabyte file was going. At 2.3 seconds three small files arrived, and the large one was pre-empted at the next chunk boundary. The 20 kilobyte file waited a tenth of a second. Waiting, turnaround and response are measured per file: the averages were 1.26, 3.49 and 0.55 seconds.",
		ask: "The seven policies: first come first served, shortest job first, shortest remaining time first, longest job first, longest remaining time first, Round Robin with a quantum of four chunks, and priority with ageing, where a waiting file gains one level every 10 seconds so it cannot starve. At most four files are in progress at once: admission control. Response is first chunk minus arrival; turnaround is last byte handed over minus arrival; waiting is turnaround minus time on the link.",
		sources: "compat/devices.md, scheduling table, run A (SRTF: 1.26 / 3.49 / 0.55, 4 switches, 1 pre-emption, 3.0 MB/s; 'pre-empted at 2.4 s'; per-file waits 0.10, 0.42, 1.70, 2.84 s). Per-file response and turnaround from the app's own screenshot of that run (assets/gantt-srtf.png is a crop of it).",
	});
	const map = [["processor", "the link to the phone"], ["process", "one file"], ["burst time", "the file's size"], ["time slice", "one 256 KiB chunk"]];
	const mw = (CW - 0.6) / 4;
	map.forEach(([a, b], i) => {
		const x = MX + i * (mw + 0.2);
		panel(s, x, 1.9, mw, 0.62);
		T(s, [{ text: a + "  ", options: { bold: true, color: K.acc } }, { text: "= " + b, options: { color: K.text } }], x + 0.15, 1.9, mw - 0.3, 0.62, { fontSize: 13.5, valign: "middle" });
	});
	// Gantt screenshot on a white card
	const gy = 2.72, gh = 1.5;
	s.addShape(pres.ShapeType.roundRect, { x: MX, y: gy, w: CW, h: gh, rectRadius: 0.06, fill: { color: K.white }, line: { color: K.line, width: 1 } });
	fit(s, path.join(ASSETS, "gantt-srtf.png"), MX + 0.1, gy + 0.06, CW - 0.2, gh - 0.12, "Gantt chart from the app: video.bin pre-empted by notes.txt, doc.pdf and photo.jpg, then resumed");
	M(s, "screenshot of the app: policy SRTF, four files, over Wi-Fi", MX, gy + gh + 0.05, 8, 0.22, { fontSize: 10 });
	// Table
	const head = (t, align) => ({ text: t, options: { bold: true, color: K.muted, align: align || "right", fontFace: MONO, fontSize: 10.5 } });
	const cell = (t, o = {}) => ({ text: t, options: Object.assign({ align: "right", color: K.text }, o) });
	const rows = [
		[head("file", "left"), head("size"), head("response"), head("waiting"), head("turnaround")],
		[cell("video.bin", { align: "left" }), cell("24 MB"), cell("0.00 s"), cell("2.84 s"), cell("8.93 s")],
		[cell("photo.jpg", { align: "left" }), cell("2 MB"), cell("1.70 s"), cell("1.70 s"), cell("2.94 s")],
		[cell("doc.pdf", { align: "left" }), cell("600 KB"), cell("0.42 s"), cell("0.42 s"), cell("1.70 s")],
		[cell("notes.txt", { align: "left" }), cell("20 KB"), cell("0.10 s"), cell("0.10 s"), cell("0.42 s")],
	];
	s.addTable(rows, { x: MX, y: 4.62, w: 6.6, colW: [1.7, 1.0, 1.3, 1.2, 1.4], rowH: 0.36, fontFace: BODY, fontSize: 13, color: K.text,
		border: { type: "solid", pt: 0.75, color: K.line }, fill: { color: K.panel }, valign: "middle", margin: [0.02, 0.1, 0.02, 0.1] });
	// Averages
	const nx = 7.65, nw = 1.65;
	[["1.26 s", "average waiting"], ["3.49 s", "average turnaround"], ["0.55 s", "average response"]].forEach(([v, l], i) =>
		big(s, v, l, nx + i * (nw + 0.08), 4.5, nw, { size: 32, gap: 0.62, lfs: 12, lh: 0.3 }));
	T(s, "1 pre-emption, 4 context switches. Every file's SHA-256 matched.", nx, 5.55, 5.1, 0.3, { fontSize: 12.5, color: K.muted });
	M(s, "FCFS  ·  SJF  ·  SRTF (default)  ·  LJF  ·  LRTF\nRound Robin  ·  Priority with ageing", nx, 5.95, 5.1, 0.5, { color: K.text, fontSize: 11 });
}

// =============================================================================================
// 10. Choosing a policy
// =============================================================================================
{
	const s = slide({ label: "Choosing a policy", seconds: 35, kicker: "4  ·  CPU scheduling",
		title: "Which policy? The recorded workload is replayed under all seven",
		chip: ["simulated on the recorded workload", K.amber],
		say: "Live runs cannot be compared fairly: the Wi-Fi link was twice as fast in one run as in the next. So the app records the real arrivals and sizes and replays that workload under every policy. The top bar is measured; the rest are simulated and labelled so. Here three equal files were sent with Round Robin. Measured waiting was 1.06 seconds, simulated 1.02. First come first served waits 0.57. Round Robin answers sooner but everyone waits longer. The rule is stated: lowest average wait, then fewest switches. With mixed sizes the answer becomes shortest remaining time first.",
		ask: "For the mixed workload of five files the replay gave shortest remaining time first 1.67 seconds against 2.86 for first come first served, 41 percent less. The replay is given the measured link speed and a fixed cost per file fitted from the delivered files. It does not model the limit of four files in progress.",
		sources: "Round Robin workload: compat/devices.md run C (measured 1.06 s, 7.0 MB/s) and the app's policy table in the screenshot of that run (simulated rows). Mixed workload: the app's verdict in the screenshot of run H ('SRTF 1.67 s, 41% less than FCFS 2.86 s', 5 files). Link speeds 3.0 and 6.7 MB/s: devices.md runs A and B. Rule: PolicyAdvisor.cs.",
	});
	T(s, "Average waiting time, seconds", MX, 1.9, 6, 0.3, { fontSize: 15, bold: true });
	M(s, "three files of 4 MB arriving together, link 7.0 MB/s", MX, 2.22, 7, 0.22, { fontSize: 10.5 });
	const data = [
		["Round Robin (q = 4)", 1.06, "measured", K.acc],
		["FCFS", 0.57, "recommended: 2 switches", K.blue],
		["SJF", 0.57, "", K.blue], ["SRTF", 0.57, "", K.blue], ["LJF", 0.57, "", K.blue],
		["Round Robin (q = 4)", 1.02, "11 switches", K.blue],
		["Priority with ageing", 1.11, "", K.blue], ["LRTF", 1.13, "", K.blue],
	];
	const lx = MX, lw = 2.35, bx = lx + lw + 0.1, scale = 2.9 / 1.2, y0 = 2.62, pitch = 0.5;
	data.forEach(([name, v, note, col], i) => {
		const y = y0 + i * pitch + (i > 0 ? 0.12 : 0);
		T(s, name, lx, y, lw, 0.36, { fontSize: 13, align: "right", valign: "middle", color: i === 0 ? K.text : K.muted, bold: i === 0 });
		s.addShape(pres.ShapeType.rect, { x: bx, y: y + 0.04, w: v * scale, h: 0.28, fill: { color: col }, line: { color: col, width: 0 } });
		T(s, [{ text: v.toFixed(2), options: { bold: true, color: K.text } }, { text: note ? "   " + note : "", options: { color: i === 0 ? K.acc : K.muted, fontSize: 11 } }],
			bx + v * scale + 0.1, y, 2.6, 0.36, { fontSize: 13, valign: "middle" });
	});
	arrow(s, bx, y0 - 0.02, bx, y0 + 8 * pitch + 0.08, { head: false, color: K.line, w: 1 });
	M(s, "simulated", lx, y0 + 0.5 + 0.12 - 0.02, 0.9, 0.2, { fontSize: 9.5, color: K.blue });

	const rx = 8.3, rw = W - MX - rx;
	panel(s, rx, 1.95, rw, 1.45, { line: K.acc, lw: 1.25, fill: K.panel2 });
	M(s, "the rule", rx + 0.25, 2.05, 3, 0.22, { color: K.acc });
	T(s, "Lowest average waiting time. Among policies within 1% of it, the fewest context switches.", rx + 0.25, 2.35, rw - 0.5, 0.95, { fontSize: 15 });
	panel(s, rx, 3.6, rw, 1.55);
	M(s, "a different workload, a different answer", rx + 0.25, 3.7, 4, 0.22, { color: K.acc });
	T(s, [{ text: "Mixed sizes, 5 files: ", options: { color: K.muted } }, { text: "SRTF 1.67 s", options: { bold: true } },
		{ text: " against FCFS 2.86 s, 41% less waiting (simulated).", options: { color: K.muted } }], rx + 0.25, 4.0, rw - 0.5, 1.05, { fontSize: 15 });
	panel(s, rx, 5.35, rw, 1.4);
	M(s, "why replay, not two live runs", rx + 0.25, 5.45, 4, 0.22, { color: K.acc });
	T(s, "The Wi-Fi link ran at 3.0 MB/s in one live run and 6.7 MB/s in the next. Live runs are not comparable.", rx + 0.25, 5.75, rw - 0.5, 0.95, { fontSize: 13.5, color: K.muted });
}

// =============================================================================================
// 11. Deadlock
// =============================================================================================
{
	const s = slide({ label: "Deadlock", seconds: 40, kicker: "5  ·  deadlock",
		title: "Deadlock is prevented by lock order; detection and recovery are demonstrated",
		say: "Sending files shares two things between threads, the transfer table and the phone's folder, each behind a lock. Deadlock needs four conditions at once, and I remove circular wait: every lock has a rank, and the lock manager refuses any request that is not in rising rank. That is prevention, and it is in force. During real transfers nothing was refused and no cycle was found. Since the product cannot deadlock, detection and recovery are a demonstration, labelled as one. Two real threads take the locks in opposite orders with ordering off. The manager finds the cycle in its wait-for graph, and the victim releases its lock, backs off and retries.",
		ask: "In the recorded demonstration run the cycle was found at 2.61 milliseconds, the victim backed off 30 milliseconds, and both threads had finished at 35.39 milliseconds. The check happens before a thread waits: would this wait close a cycle? The Banker's algorithm is not used, because it needs every thread's maximum claim in advance and this program does not have that.",
		sources: "LockManager.cs; OsCatalogue 'deadlock'. Live counters (taken 336 and 10 times, refused 0, cycles 0): screenshot of the Deadlock view during the 31 December session. Demonstration times (2.61 ms, 30 ms back-off, 35.39 ms): screenshot of a recorded demonstration run in the app's offline preview; laptop only, no phone involved.",
	});
	// Left: prevention
	const lw = 5.75;
	chip(s, "in the product", K.green, MX, 1.95, 1.75);
	T(s, "Prevention: ranked lock order", MX + 1.95, 1.93, 3.8, 0.34, { fontSize: 16, bold: true });
	node(s, MX + 0.2, 2.6, 2.2, 0.85, "transfer table", "lock, rank 10", { fs: 14, sfs: 11, subMono: true, line: K.blue, lw: 1.25 });
	node(s, MX + 3.3, 2.6, 2.2, 0.85, "phone folder", "lock, rank 20", { fs: 14, sfs: 11, subMono: true, line: K.blue, lw: 1.25 });
	arrow(s, MX + 2.4, 3.02, MX + 3.3, 3.02, { color: K.green, w: 2 });
	M(s, "rising rank only", MX + 2.0, 3.5, 1.7, 0.22, { align: "center", color: K.green, fontSize: 10.5 });
	T(s, "The four conditions", MX, 4.0, lw, 0.3, { fontSize: 13.5, bold: true });
	T(s, [
		{ text: "mutual exclusion   ·   hold and wait   ·   no pre-emption", options: { color: K.muted, breakLine: true } },
		{ text: "circular wait", options: { color: K.red, strike: "sngStrike" } },
		{ text: "   removed by the rank rule", options: { color: K.green, bold: true } },
	], MX, 4.33, lw, 0.6, { fontSize: 13.5 });
	panel(s, MX, 5.15, lw, 1.6);
	M(s, "during real transfers", MX + 0.25, 5.25, 4, 0.22, { color: K.acc });
	big(s, "0", "requests refused", MX + 0.25, 5.42, 1.7, { size: 34, gap: 0.62, lfs: 12, lh: 0.3 });
	big(s, "0", "cycles found", MX + 2.05, 5.42, 1.5, { size: 34, gap: 0.62, lfs: 12, lh: 0.3 });
	T(s, "Locks taken 336 and 10 times in that session.", MX + 3.6, 5.6, 2.0, 0.9, { fontSize: 12, color: K.muted });

	// Right: demonstration
	const rx = 6.85, rw = W - MX - rx;
	frame(s, rx, 1.82, rw, 4.93, { line: K.amber, dash: "dash" });
	chip(s, "demonstration", K.amber, rx + 0.25, 1.95, 1.65);
	T(s, "Detection and recovery", rx + 2.1, 1.93, 3.6, 0.34, { fontSize: 16, bold: true });
	const gx = rx + 0.45, gy = 2.6, nw = 1.9, nh = 0.7, dx = 3.1, dy = 1.45;
	const thread = (x, y, t) => {
		s.addShape(pres.ShapeType.roundRect, { x, y, w: nw, h: nh, rectRadius: 0.35, fill: { color: K.panel }, line: { color: K.amber, width: 1.5 } });
		s.addText([{ text: t, options: { bold: true, fontSize: 13.5, color: K.text, breakLine: true } }, { text: "thread", options: { fontSize: 10.5, color: K.muted, fontFace: MONO } }],
			{ x, y, w: nw, h: nh, margin: 0, isTextBox: true, fontFace: BODY, align: "center", valign: "middle" });
	};
	thread(gx, gy, "send 1");
	node(s, gx + dx, gy, nw, nh, "transfer table", "lock, rank 10", { fs: 13.5, sfs: 10.5, subMono: true, line: K.blue, lw: 1.25 });
	thread(gx + dx, gy + dy, "send 2");
	node(s, gx, gy + dy, nw, nh, "phone folder", "lock, rank 20", { fs: 13.5, sfs: 10.5, subMono: true, line: K.blue, lw: 1.25 });
	arrow(s, gx + dx, gy + nh / 2, gx + nw, gy + nh / 2, { color: K.text });
	M(s, "is held by", gx + nw, gy + 0.08, dx - nw, 0.22, { align: "center", color: K.text, fontSize: 10 });
	arrow(s, gx + nw / 2, gy + nh, gx + nw / 2, gy + dy, { color: K.red, dash: "dash" });
	M(s, "waits for", gx + nw / 2 + 0.1, gy + nh + 0.26, 1.0, 0.22, { color: K.red, fontSize: 10 });
	arrow(s, gx + nw, gy + dy + nh / 2, gx + dx, gy + dy + nh / 2, { color: K.text });
	M(s, "is held by", gx + nw, gy + dy + 0.08, dx - nw, 0.22, { align: "center", color: K.text, fontSize: 10 });
	arrow(s, gx + dx + nw / 2, gy + dy, gx + dx + nw / 2, gy + nh, { color: K.red, dash: "dash" });
	M(s, "requests", gx + dx + nw / 2 - 0.95, gy + nh + 0.26, 0.85, 0.22, { color: K.red, fontSize: 10, align: "right" });
	T(s, "cycle", gx + nw, gy + nh + 0.2, dx - nw, 0.35, { align: "center", color: K.red, bold: true, fontSize: 15 });
	const steps = [
		["2.61 ms", "the detector sees that the request would close a cycle in the wait-for graph"],
		["victim", "send 2 gives up its lock, backs off 30 ms, retries in rank order"],
		["35.39 ms", "both threads have finished"],
	];
	steps.forEach(([a, b], i) => {
		const y = 5.0 + i * 0.55;
		M(s, a, rx + 0.3, y, 1.05, 0.5, { color: K.amber, fontSize: 11.5, bold: true });
		T(s, b, rx + 1.4, y - 0.02, rw - 1.65, 0.52, { fontSize: 12.5, color: K.text });
	});
}

// =============================================================================================
// 12. Memory management
// =============================================================================================
{
	const s = slide({ label: "Memory management", seconds: 30, kicker: "6  ·  memory management",
		title: "A fixed pool of equal buffers keeps memory flat, whatever the file size",
		chip: MEASURED,
		say: "All chunk memory comes from one pool: 29 buffers of 256 kibibytes, about 7 megabytes, created once and reused. Equal blocks leave no holes, the idea behind paging. The number is derived from four files in progress. In three measured runs at most 21 were in use and no request waited. Sending a 120 megabyte file left the working set at about 200 megabytes, the same as before. Not used: first, best and worst fit, since one block size needs no fitting. Page replacement exists only as a tested block cache, so it is replay only.",
		ask: "Why 29: four files in progress, each with two buffers of two chunks and one chunk in each of three stages, plus one. So the pool is never the reason nothing moves; the bounded buffers are what make a reader wait. Without the pool, a new buffer per chunk would create gigabytes of garbage for a large file.",
		sources: "compat/devices.md file-sending section ('at most 21 of the 29 pool blocks were in use at once; no rent ever waited'; '120 MB ... working set stayed at about 200 MB'). SendEngine.cs for 29 = 4 x (2 x 2 + 3) + 1 and 256 KiB. OsCatalogue 'memory' and 'cache' (replay only).",
	});
	T(s, "29 buffers of 256 KiB, allocated once: about 7 MB", MX, 1.95, 6.2, 0.34, { fontSize: 16, bold: true });
	const sq = 0.46, sg = 0.1, gx = MX, gy = 2.55;
	for (let i = 0; i < 29; i++) {
		const x = gx + (i % 10) * (sq + sg), y = gy + Math.floor(i / 10) * (sq + sg);
		const used = i < 21;
		s.addShape(pres.ShapeType.roundRect, { x, y, w: sq, h: sq, rectRadius: 0.06, fill: { color: used ? K.acc : K.bg }, line: { color: used ? K.acc : K.line, width: 1.25 } });
	}
	T(s, [{ text: "21 of 29", options: { bold: true, color: K.acc } }, { text: "  most in use at once, over three measured runs", options: { color: K.muted } }], MX, 4.35, 6.0, 0.3, { fontSize: 14 });
	T(s, [{ text: "0", options: { bold: true, color: K.acc } }, { text: "  requests for a buffer that had to wait", options: { color: K.muted } }], MX, 4.72, 6.0, 0.3, { fontSize: 14 });
	panel(s, MX, 5.3, 5.55, 1.45);
	M(s, "why 29", MX + 0.25, 5.4, 3, 0.22, { color: K.acc });
	M(s, "4 files x (2 buffers x 2 chunks + 3 stages) + 1", MX + 0.25, 5.72, 5.1, 0.25, { color: K.text, fontSize: 12 });
	T(s, "Equal blocks leave no holes between them: the idea behind paging.", MX + 0.25, 6.08, 5.1, 0.55, { fontSize: 12.5, color: K.muted });

	const rx = 6.85, rw = W - MX - rx;
	panel(s, rx, 1.95, rw, 1.95, { fill: K.panel2, line: K.acc, lw: 1.25 });
	big(s, "about 200 MB", "PhoneFusion's working set while sending a 120 MB file: the same as before the transfer", rx + 0.3, 2.05, rw - 0.6, { size: 40, gap: 0.85, lfs: 14, lh: 0.8 });
	T(s, "Not used, and why", rx, 4.2, rw, 0.3, { fontSize: 15, bold: true });
	const nu = [
		["not used", K.muted, "First fit, best fit, worst fit", "Every block is the same size, so nothing has to be fitted."],
		["replay only", K.amber, "Page replacement: FIFO, LRU, Clock", "Written and tested as a block cache. No feature uses it yet."],
	];
	nu.forEach(([tag, col, a, b], i) => {
		const y = 4.65 + i * 1.08;
		panel(s, rx, y, rw, 0.95);
		chip(s, tag, col, rx + 0.2, y + 0.12, 1.35);
		T(s, a, rx + 1.75, y + 0.1, rw - 1.95, 0.3, { fontSize: 14, bold: true });
		T(s, b, rx + 1.75, y + 0.47, rw - 1.95, 0.4, { fontSize: 12.5, color: K.muted });
	});
}

// =============================================================================================
// 13. Protection and the kernel interface
// =============================================================================================
{
	const s = slide({ label: "Protection and the kernel interface", seconds: 35, kicker: "protection and the kernel interface",
		title: "What the phone's kernel lets the shell user read, and what it refuses",
		chip: LIVE,
		say: "Android gives an ordinary app no view of other processes. So the agent is not an installed app: the debugging shell starts it, and it runs as the shell user. The kernel decides access by identity. As that user the agent can read the files under /proc and report each process's priority, nice value and scheduling group, so the phone's own scheduler is observed live. Where the kernel refuses, as with the pressure files, the dashboard says 'not allowed' and shows no zero. On the laptop the saved PIN is encrypted with a key that exists only after a Windows Hello fingerprint check.",
		ask: "Scheduling groups seen: top-app for the app on screen, foreground, background and others. PhoneFusion observes the phone's scheduler; it does not implement one that runs there. The agent's own cost fell from about 16 to about 6 percent of one core after the process table was scanned every third sample. The PIN is encrypted with AES-256-GCM; the key is the SHA-256 of a Hello signature over a stored random challenge. The stated cost: whoever can pass Windows Hello on this account can recover the PIN.",
		sources: "compat/devices.md, 30 December ('40 processes with state, priority, nice value and scheduling group'; agent cost 'About 6% of one core', was 14 to 16%; pressure files 'Permission denied even to the shell user'); hotspot section ('need root ... refused for the shell user'). PinVault.cs for AES-256-GCM and the Hello signature. OsCatalogue 'kernel', 'phone-scheduler'.",
	});
	const lw = 7.0;
	M(s, "on the phone", MX, 1.95, 3, 0.25, { color: K.acc, fontSize: 12 });
	node(s, MX, 2.3, 1.75, 0.7, "debugging shell", "", { fs: 13 });
	node(s, MX + 2.2, 2.3, 1.6, 0.7, "app_process", "", { fs: 13, });
	node(s, MX + 4.25, 2.3, lw - 4.25, 0.7, "agent, as the shell user", "not an installed app", { fs: 13, sfs: 11, line: K.blue, lw: 1.25 });
	arrow(s, MX + 1.75, 2.65, MX + 2.2, 2.65); arrow(s, MX + 3.8, 2.65, MX + 4.25, 2.65);
	const acc = [
		["allowed", K.green, "/proc/stat, /proc/meminfo, /proc/<pid>", "per-core load, memory, 40 busiest processes with priority, nice value, group"],
		["refused", K.red, "/proc/pressure/*", "permission denied; the dashboard prints \"not allowed\", not zero"],
		["refused", K.red, "forced low-latency Wi-Fi commands", "need root on this phone"],
	];
	acc.forEach(([tag, col, a, b], i) => {
		const y = 3.25 + i * 0.86;
		panel(s, MX, y, lw, 0.76);
		chip(s, tag, col, MX + 0.18, y + 0.23, 1.0);
		M(s, a, MX + 1.35, y + 0.08, lw - 1.5, 0.25, { color: K.text, fontSize: 12 });
		T(s, b, MX + 1.35, y + 0.36, lw - 1.5, 0.36, { fontSize: 11.5, color: K.muted });
	});
	T(s, "Scheduling groups read:", MX, 5.98, 2.3, 0.3, { fontSize: 12.5, color: K.muted, valign: "middle" });
	let gx = MX + 2.35;
	["top-app", "foreground", "background"].forEach((g) => { gx += chip(s, g, K.blue, gx, 5.98, 0.105 * g.length + 0.35) + 0.12; });
	T(s, "Agent's own cost: about 6% of one phone core at one sample a second (was 14 to 16%).", MX, 6.4, lw, 0.3, { fontSize: 12.5, color: K.muted });

	const rx = 8.05, rw = W - MX - rx;
	M(s, "on the laptop: the saved PIN", rx, 1.95, 4, 0.25, { color: K.acc, fontSize: 12 });
	const steps = [
		["Windows Hello checks the fingerprint", K.line],
		["Hello signs a stored random challenge", K.line],
		["SHA-256 of the signature is the AES-256-GCM key; it is never stored", K.acc],
		["PIN decrypted and typed on the phone", K.line],
	];
	steps.forEach(([t, c], i) => {
		const y = 2.3 + i * 0.86;
		node(s, rx, y, rw, 0.62, t, "", { fs: 12.5, line: c, lw: c === K.acc ? 1.5 : 1 });
		if (i < steps.length - 1) arrow(s, rx + rw / 2, y + 0.62, rx + rw / 2, y + 0.86);
	});
	T(s, [{ text: "Stated cost  ", options: { bold: true, color: K.amber } },
		{ text: "whoever can pass Windows Hello on this account can recover the PIN.", options: { color: K.muted } }], rx, 5.75, rw, 0.9, { fontSize: 13 });
}

// =============================================================================================
// 14. One touch, end to end
// =============================================================================================
section("End to end and evidence");
{
	const s = slide({ label: "One touch, end to end", seconds: 40, kicker: "how the phone runs on Windows",
		title: "One swipe, followed from the touchpad to the phone and back as a picture",
		chip: MEASURED,
		say: "This is how the phone runs on Windows, following one swipe. Two fingers move on the touchpad. Windows calls the hook on its own thread, which queues the event. The swipe thread writes one line into a pipe, the standard input of a child process. That carries it over the cable or Wi-Fi to the debugging daemon and into the agent, which injects a real touch. The app redraws. On the way back the phone's hardware encoder compresses the screen, scrcpy's server sends it over a socket to the mirror process, and the graphics card decodes it into the window. Measured from touch to visible change: 75 milliseconds median on the cable, 84 over Wi-Fi.",
		ask: "The command path alone, laptop to injector and back, has a median of 2.3 to 7.1 milliseconds and a worst case of 32. Four engine settings were tried on a direct Wi-Fi link and none lowered the median, so about 75 milliseconds is the floor of this pipeline with this measuring method, which itself steps in 8 milliseconds. Ordinary mouse clicks and keys travel through scrcpy's own control channel; the path shown is the two-finger swipe.",
		sources: "compat/devices.md: 'Two-finger touchpad swipe' (command path median 2.3-7.1 ms, worst 32 ms; touch to visible change median 75 ms, p95 83 ms, n=30); 'Wireless' (84 / 100 ms, n=30); 'Looking for delay to remove' (four settings, 'about 75 ms is the floor'). Laptop section for Direct3D 11 decoding and the H.264 hardware encoder.",
	});
	const lx0 = MX, lw = 7.35, px0 = 8.55, pw = W - MX - px0;
	frame(s, lx0, 1.85, lw, 3.35);
	M(s, "LAPTOP", lx0 + 0.15, 1.92, 2, 0.22, { color: K.text, bold: true });
	frame(s, px0, 1.85, pw, 3.35, { line: K.blue });
	M(s, "PHONE", px0 + 0.15, 1.92, 2, 0.22, { color: K.text, bold: true });
	M(s, "USB or\nWi-Fi", lx0 + lw, 3.28, px0 - lx0 - lw, 0.5, { align: "center", fontSize: 10.5 });
	// Top row: the touch going out
	const y1 = 2.3, bh = 0.95;
	const top = [
		[lx0 + 0.15, 1.2, "touchpad", "two fingers"],
		[lx0 + 1.95, 1.55, "mouse-hook", "thread, highest"],
		[lx0 + 4.1, 1.6, "touchpad-swipe", "thread, sends"],
		[lx0 + 6.05, 1.15, "touch", "child process"],
	];
	top.forEach(([x, w, a, b]) => node(s, x, y1, w, bh, a, b, { fs: 12.5, sfs: 10.5, line: K.acc }));
	const lab1 = [["hook", top[0][0] + top[0][1], top[1][0]], ["queue", top[1][0] + top[1][1], top[2][0]], ["pipe", top[2][0] + top[2][1], top[3][0]]];
	lab1.forEach(([t, a, b]) => { arrow(s, a, y1 + bh / 2, b, y1 + bh / 2, { color: K.acc }); M(s, t, a - 0.1, y1 + 0.16, b - a + 0.2, 0.22, { align: "center", fontSize: 9.5, color: K.acc }); });
	const ptop = [[px0 + 0.15, 0.8, "adbd", "daemon"], [px0 + 1.2, 1.75, "agent", "injects, as shell user"], [px0 + 3.2, pw - 3.35, "app", "reacts"]];
	ptop.forEach(([x, w, a, b]) => node(s, x, y1, w, bh, a, b, { fs: 12.5, sfs: 10.5, line: K.acc }));
	arrow(s, top[3][0] + top[3][1], y1 + bh / 2, ptop[0][0], y1 + bh / 2, { color: K.acc });
	arrow(s, ptop[0][0] + ptop[0][1], y1 + bh / 2, ptop[1][0], y1 + bh / 2, { color: K.acc });
	arrow(s, ptop[1][0] + ptop[1][1], y1 + bh / 2, ptop[2][0], y1 + bh / 2, { color: K.acc });
	// Bottom row: the picture coming back
	const y2 = 3.95;
	const pbot = [[px0 + 3.2, pw - 3.35, "screen", "drawn"], [px0 + 1.5, 1.45, "encoder", "H.264, hardware"], [px0 + 0.15, 1.1, "scrcpy", "server"]];
	pbot.forEach(([x, w, a, b]) => node(s, x, y2, w, bh, a, b, { fs: 12.5, sfs: 10.5, line: K.blue }));
	arrow(s, ptop[2][0] + ptop[2][1] / 2, y1 + bh, pbot[0][0] + pbot[0][1] / 2, y2, { color: K.muted });
	arrow(s, pbot[0][0], y2 + bh / 2, pbot[1][0] + pbot[1][1], y2 + bh / 2, { color: K.blue });
	arrow(s, pbot[1][0], y2 + bh / 2, pbot[2][0] + pbot[2][1], y2 + bh / 2, { color: K.blue });
	const lbot = [[lx0 + 5.5, 1.7, "mirror", "child process, scrcpy"], [lx0 + 3.0, 1.9, "GPU decode", "Direct3D 11"], [lx0 + 0.6, 1.8, "phone window", "picture changes"]];
	lbot.forEach(([x, w, a, b]) => node(s, x, y2, w, bh, a, b, { fs: 12.5, sfs: 10.5, line: K.blue }));
	arrow(s, pbot[2][0], y2 + bh / 2, lbot[0][0] + lbot[0][1], y2 + bh / 2, { color: K.blue });
	M(s, "socket", lbot[0][0] + lbot[0][1], y2 + 0.14, pbot[2][0] - lbot[0][0] - lbot[0][1], 0.22, { align: "center", fontSize: 9.5, color: K.blue });
	arrow(s, lbot[0][0], y2 + bh / 2, lbot[1][0] + lbot[1][1], y2 + bh / 2, { color: K.blue });
	arrow(s, lbot[1][0], y2 + bh / 2, lbot[2][0] + lbot[2][1], y2 + bh / 2, { color: K.blue });
	// Numbers
	big(s, "75 ms", "touch to visible change, median, by cable (p95 83 ms, n = 30)", MX, 5.4, 3.9, { size: 40, gap: 0.8, lfs: 12.5, lh: 0.5 });
	big(s, "84 ms", "the same over Wi-Fi (p95 100 ms, n = 30)", 4.75, 5.4, 3.4, { size: 40, gap: 0.8, lfs: 12.5, lh: 0.5, color: K.blue });
	big(s, "2.3 to 7.1 ms", "command path alone, laptop to injector and back, median (worst 32 ms)", 8.55, 5.4, pw, { size: 40, gap: 0.8, lfs: 12.5, lh: 0.5, color: K.text });
}

// =============================================================================================
// 15. Measured results
// =============================================================================================
{
	const s = slide({ label: "Measured results", seconds: 30, kicker: "results",
		title: "Measured on the real phone, each with its condition",
		chip: ["one phone, one laptop", K.amber],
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
	const tw = (CW - 0.5) / 3, th = 2.25;
	tiles.forEach(([v, a, b], i) => {
		const x = MX + (i % 3) * (tw + 0.25), y = 1.9 + Math.floor(i / 3) * (th + 0.22);
		panel(s, x, y, tw, th);
		T(s, v, x + 0.3, y + 0.2, tw - 0.6, 0.95, { fontSize: 54, bold: true, color: K.acc });
		T(s, a, x + 0.3, y + 1.2, tw - 0.6, 0.35, { fontSize: 15, bold: true });
		T(s, b, x + 0.3, y + 1.58, tw - 0.6, 0.5, { fontSize: 12, color: K.muted });
	});
}

// =============================================================================================
// 16. The dashboard
// =============================================================================================
{
	const dir = path.join(ASSETS, "dashboard");
	const shots = fs.existsSync(dir) ? fs.readdirSync(dir).filter((f) => /\.(png|jpe?g)$/i.test(f)).sort() : [];
	const s = slide({ label: "The live monitoring dashboard", seconds: 30, kicker: "monitoring",
		title: "The live dashboard: the phone's kernel figures and PhoneFusion's own state",
		chip: LIVE,
		say: "The monitoring dashboard. Phone figures come from the agent once a second: load per core, memory, battery, and the busiest processes with their scheduling group. Laptop figures come from the supervisor, Windows and the transfer engine: child processes, threads, the file queue, the buffers, the pool and the locks. Each tile opens the live view behind it.",
		ask: "The agent runs only while the dashboard is open, so the phone pays nothing otherwise. Where the phone refuses a figure, the dashboard says 'not allowed' and does not show a zero.",
		sources: "compat/devices.md, 30 December 'dashboard' section. " + (shots.length ? "Screenshot: assets/dashboard/" + shots[0] + "." : "PLACEHOLDER: no screenshot was in assets/dashboard/ when this was built. Copy the final dashboard screenshot there and run build-deck.js again."),
		placeholder: shots.length === 0,
	});
	const bx = MX, by = 1.85, bw = CW, bh = 4.95;
	if (shots.length) {
		const r = fit(s, path.join(dir, shots[0]), bx, by, bw, bh, "Screenshot of the PhoneFusion monitoring dashboard");
		frame(s, r.x, r.y, r.w, r.h, { r: 0.01 });
	} else {
		frame(s, bx, by, bw, bh, { line: K.amber, dash: "dash" });
		T(s, "Placeholder: dashboard screenshot", bx, by + 1.7, bw, 0.6, { fontSize: 28, bold: true, color: K.amber, align: "center" });
		M(s, "put the final screenshot in docs/presentation/assets/dashboard/ and run build-deck.js again", bx, by + 2.45, bw, 0.3, { align: "center", fontSize: 13, color: K.text });
	}
}

// =============================================================================================
// 17. Limits and next steps
// =============================================================================================
{
	const s = slide({ label: "Limits and what comes next", seconds: 30, kicker: "limits",
		title: "Limits, stated plainly, and what comes next",
		say: "The limits. One phone and one laptop tested. USB debugging must be enabled once on the phone, and after a phone restart the cable is needed once more. Files go laptop to phone only. Calls through the laptop are work in progress and off by default. Three things are labelled for what they are: deadlock detection is a demonstration, the policy comparison is a simulation, the block cache is replay only. Next: a second phone and computer, files in the other direction, notifications, and calls.",
		ask: "Calls: both directions were clear in one real call, but echo is not solved and the test laptop's sound driver offers no echo cancellation. The PIN pad, banking apps and paid video show black because Android hides them from every capture.",
		sources: "docs/COMPATIBILITY.md sections 1 and 3; compat/devices.md ('Calls through the laptop: parked', 'CallsThroughLaptop is off by default'; 'Not tested' lists); DEVELOPMENT_PLAN.md section 0.",
	});
	const colW = (CW - 0.4) / 2;
	T(s, "Limits", MX, 1.9, colW, 0.3, { fontSize: 16, bold: true });
	const limits = [
		["tested", "One phone (Android 15) and one laptop (Windows 11). Nothing else."],
		["set-up", "USB debugging must be enabled once on the phone."],
		["wireless", "After a phone restart the cable is needed once more."],
		["files", "Laptop to phone only."],
		["calls", "Through the laptop: work in progress, off by default. Echo not solved."],
		["capture", "PIN pad, banking apps, paid video: Android shows them black."],
	];
	limits.forEach(([k, t], i) => {
		const y = 2.32 + i * 0.6;
		panel(s, MX, y, colW, 0.5);
		M(s, k, MX + 0.18, y, 1.0, 0.5, { color: K.amber, valign: "middle", fontSize: 11.5 });
		T(s, t, MX + 1.2, y, colW - 1.35, 0.5, { fontSize: 12.5, valign: "middle" });
	});
	const rx = MX + colW + 0.4;
	T(s, "Labelled for what they are", rx, 1.9, colW, 0.3, { fontSize: 16, bold: true });
	const lab = [
		["demonstration", "Deadlock detection and recovery. The product prevents deadlock by lock order."],
		["simulation", "The policy comparison: the real recorded workload, replayed."],
		["replay only", "Page replacement in the block cache. No feature uses it."],
	];
	lab.forEach(([k, t], i) => {
		const y = 2.32 + i * 0.6;
		panel(s, rx, y, colW, 0.5);
		M(s, k, rx + 0.18, y, 1.45, 0.5, { color: K.amber, valign: "middle", fontSize: 11.5 });
		T(s, t, rx + 1.65, y, colW - 1.8, 0.5, { fontSize: 12, valign: "middle" });
	});
	T(s, "Next", rx, 4.3, colW, 0.3, { fontSize: 16, bold: true });
	const next = ["A second phone maker and a second computer", "Files from the phone to the laptop", "Phone notifications on the laptop", "Calls: echo handling, answer and hang-up"];
	next.forEach((t, i) => {
		const y = 4.72 + i * 0.5;
		dot(s, i + 1, rx, y, K.blue);
		T(s, t, rx + 0.6, y, colW - 0.6, 0.42, { fontSize: 14, valign: "middle" });
	});
}

// =============================================================================================
// 18. Demo plan and close
// =============================================================================================
{
	const s = slide({ label: "Demonstration and close", seconds: 20, kicker: "demonstration",
		title: "Live demonstration: six things to make happen on screen",
		say: "Now the demonstration. Open the phone and swipe. End the mirror process and read out the exit code, the delay and the recovery time. Send one large and two small files and watch a small one overtake. Watch a reader block on a full buffer. Provoke a deadlock with ordering off, then on. Finish on the dashboard. A phone session, run as a small operating system. Thank you.",
		ask: "If the phone is not available, PhoneFusion.exe --os-preview runs the same views with stand-in processes and files sent to a temporary folder; a banner on screen says it is a preview.",
		sources: "OsTour.cs (the app's own eight-step tour); README.md for --os-preview.",
	});
	const steps = [
		["Open the phone", "Ctrl+Alt+P. Click, type, two-finger swipe.", "processes, pipes"],
		["End the mirror process", "Read the exit code, the delay, the recovery time.", "process management"],
		["Send one large, two small files", "A small file overtakes at a chunk boundary.", "CPU scheduling"],
		["Watch the buffers", "Slots fill; \"reader blocked\" appears; the pool stays in bounds.", "bounded buffer, memory"],
		["Provoke a deadlock", "Ordering off: cycle found, victim backs off. On: refused.", "deadlock"],
		["Open the dashboard", "Cores, memory, scheduling groups, the phone's refusals.", "kernel interface"],
	];
	const tw = (CW - 0.5) / 3, th = 1.72;
	steps.forEach(([a, b, c], i) => {
		const x = MX + (i % 3) * (tw + 0.25), y = 1.9 + Math.floor(i / 3) * (th + 0.2);
		panel(s, x, y, tw, th);
		dot(s, i + 1, x + 0.22, y + 0.2);
		T(s, a, x + 0.8, y + 0.2, tw - 1.0, 0.42, { fontSize: 15.5, bold: true, valign: "middle" });
		T(s, b, x + 0.25, y + 0.78, tw - 0.5, 0.55, { fontSize: 12.5, color: K.muted });
		M(s, c, x + 0.25, y + 1.36, tw - 0.5, 0.22, { color: K.acc, fontSize: 10.5 });
	});
	T(s, "A phone session, run as a small operating system.", MX, 5.95, 8.2, 0.45, { fontSize: 22, bold: true });
	M(s, "no phone at hand: PhoneFusion.exe --os-preview runs the same views with stand-in processes, and says so on screen", MX, 6.48, CW, 0.25, { fontSize: 10.5 });
}

// =============================================================================================
// Backup slides
// =============================================================================================
section("Backup");
{
	const s = slide({ label: "Backup: compatibility", seconds: 0, kicker: "backup  ·  compatibility",
		title: "Compatibility: tested, expected, and known not to work",
		say: "For questions about other phones or computers. Tested means run on real hardware by this project: one Motorola phone on Android 15 and one Windows 11 laptop. " +
			"Expected means there is a stated reason and nobody has tried it: Windows 10, other Android versions from 8 up, with fewer features on older ones. Some makers need extra switches in developer options. " +
			"Not working: iPhones, 32-bit Windows, a second phone at the same time, and using a phone that has never had USB debugging enabled.",
		sources: "docs/COMPATIBILITY.md sections 1 to 4.",
	});
	const cols = [
		["tested", K.green, ["Motorola moto g stylus (2025)\nAndroid 15", "Laptop: Core i5-8350U, 16 GB\nWindows 11", "Engine: scrcpy 5.2, unmodified", "By cable and over Wi-Fi"]],
		["expected, not tested", K.amber, ["Windows 10 (build 19041 or later), 64-bit", "Other phones on Android 13 to 16", "Android 8 to 12, with fewer features", "Some makers need extra developer switches"]],
		["not working", K.red, ["iPhone, iPad", "32-bit Windows; Windows 8.1 and older", "Two phones at the same time", "A phone that never had USB debugging enabled"]],
	];
	const cw = (CW - 0.5) / 3;
	cols.forEach(([tag, col, items], i) => {
		const x = MX + i * (cw + 0.25);
		panel(s, x, 1.9, cw, 4.6);
		chip(s, tag, col, x + 0.25, 2.1, 0.105 * tag.length + 0.4);
		items.forEach((t, j) => T(s, t, x + 0.25, 2.7 + j * 0.9, cw - 0.5, 0.8, { fontSize: 14.5 }));
	});
}
{
	const s = slide({ label: "Backup: the wireless link", seconds: 0, kicker: "backup  ·  the wireless link",
		title: "Wireless: one cable connection, then the session moves to Wi-Fi by itself",
		chip: MEASURED,
		say: "For questions about wireless. The first time the phone is seen on the cable, it is asked to accept debugging connections over the network, its address is read and the laptop connects. The address is remembered and retried, so later the phone connects with no cable. " +
			"While Wi-Fi is up, the cable connection to the same phone is hidden from the rest of the program, so plugging in to charge disturbs nothing. If Wi-Fi drops while the cable is in, the session moves back. " +
			"Measured: touch to visible change 84 milliseconds median over Wi-Fi against 75 on the cable. On a direct link through the phone's hotspot the command round trip was 5.5 milliseconds median, 7.9 at the 95th percentile. Pulling the cable mid-session: the session continued after about one second. " +
			"The limit: the phone forgets the setting when it restarts, so the cable is needed once again.",
		sources: "WirelessLink.cs (the four steps and the limit). compat/devices.md 'Wireless' (84 / 100 ms; command round trip median 5-7 ms) and 'Direct link through the phone's hotspot' (5.5 / 7.9 / 75 ms; 'found the phone on its hotspot address in about 6 s'; 'session continued after about 1 s').",
	});
	const steps = [
		["Cable, once", "The phone is asked to accept debugging over the network; its address is read."],
		["Remembered", "The laptop keeps trying that address by itself. No cable, nothing to press."],
		["One connection", "While Wi-Fi is up, the cable connection to the same phone is hidden."],
		["Fallback", "If Wi-Fi drops while the cable is in, the session moves to the cable."],
	];
	const sw = (CW - 0.75) / 4;
	steps.forEach(([a, b], i) => {
		const x = MX + i * (sw + 0.25);
		panel(s, x, 1.95, sw, 2.05);
		dot(s, i + 1, x + 0.2, 2.1);
		T(s, a, x + 0.75, 2.1, sw - 0.9, 0.42, { fontSize: 15, bold: true, valign: "middle" });
		T(s, b, x + 0.2, 2.68, sw - 0.4, 1.2, { fontSize: 12.5, color: K.muted });
		if (i < 3) arrow(s, x + sw, 2.97, x + sw + 0.25, 2.97);
	});
	const nums = [
		["84 ms", "touch to visible change over Wi-Fi, median (cable: 75 ms)"],
		["5.5 ms", "command round trip on a direct hotspot link, median (p95 7.9 ms)"],
		["about 1 s", "to continue after the cable was pulled out mid-session"],
		["about 6 s", "to find the phone on its hotspot when started with no cable"],
	];
	nums.forEach(([v, l], i) => big(s, v, l, MX + i * (sw + 0.25), 4.3, sw, { size: 36, gap: 0.72, lfs: 12.5, lh: 0.7, color: i === 0 ? K.acc : K.text }));
	T(s, "Limit: the phone forgets the network setting when it restarts, so the cable is needed once more. An unapproved computer gets a prompt on the phone, not access.",
		MX, 6.1, CW, 0.6, { fontSize: 13, color: K.muted });
}
{
	const s = slide({ label: "Backup: fingerprint unlock", seconds: 0, kicker: "backup  ·  fingerprint unlock",
		title: "Fingerprint unlock: the laptop's reader releases the saved PIN",
		chip: MEASURED,
		say: "For questions about unlocking. Biometrics never leave a device's secure hardware, so the phone's fingerprint cannot be forwarded. What a laptop can do is type the PIN. " +
			"The PIN is stored encrypted, and the key only exists after Windows Hello has checked a fingerprint on the laptop. Then one injected swipe brings up the PIN pad, the digits are typed by the injector, and the phone unlocks. " +
			"Measured in a real use of the quick path: half a second from the fingerprint to the PIN typed, one and a half seconds to unlocked. The older path took 2.6 and 6.7 seconds. The quick path failed twice at first for a reason not found, so the fallback remains. " +
			"While the PIN pad is up the window shows black: Android hides that screen from every capture.",
		sources: "compat/devices.md 'Lock screen: black picture and slow unlock' (pad within 120 ms; digits 300 ms after the swipe, 3 of 3 runs; 0.5 s and 1.5 s; old path 2.6 s, 6.7 s and one failure; first two quick attempts did not open the phone). PhoneLock.cs, PinVault.cs.",
	});
	const steps = [
		["Click on the locked phone", "in the laptop window"],
		["Windows Hello", "fingerprint check on the laptop"],
		["Key derived", "PIN decrypted in memory"],
		["Swipe injected", "PIN pad up within 120 ms"],
		["Digits typed", "300 ms after the swipe"],
		["Unlocked", "confirmed by reading the lock state"],
	];
	const sw = (CW - 5 * 0.3) / 6;
	steps.forEach(([a, b], i) => {
		const x = MX + i * (sw + 0.3);
		node(s, x, 2.05, sw, 1.25, a, b, { fs: 13, sfs: 11, line: i === 1 || i === 2 ? K.acc : K.line });
		if (i < 5) arrow(s, x + sw, 2.67, x + sw + 0.3, 2.67);
	});
	M(s, "laptop", MX, 3.4, 3 * sw + 0.6, 0.22, { align: "center", color: K.acc });
	M(s, "phone, through the touch injector", MX + 3 * (sw + 0.3), 3.4, 3 * sw + 0.6, 0.22, { align: "center", color: K.blue });
	big(s, "0.5 s", "fingerprint accepted to PIN typed", MX, 4.05, 3.4, { size: 40, gap: 0.8, lfs: 13, lh: 0.3 });
	big(s, "1.5 s", "fingerprint accepted to unlocked, one real use", 4.4, 4.05, 3.8, { size: 40, gap: 0.8, lfs: 13, lh: 0.3 });
	big(s, "2.6 s, 6.7 s", "the older path, same evening; kept as the fallback", 8.6, 4.05, 4.1, { size: 40, gap: 0.8, lfs: 13, lh: 0.3, color: K.text });
	T(s, "Stated plainly: the quick path did not open the phone on its first two attempts (cause not found). The PIN pad itself shows black in the window, because Android hides it from capture. Only a numeric PIN on one maker's lock screen has been tried.",
		MX, 5.75, CW, 0.9, { fontSize: 13, color: K.muted });
}
{
	const s = slide({ label: "Backup: tests and topics not used", seconds: 0, kicker: "backup  ·  verification",
		title: "How it is checked, and which OS topics are not used",
		say: "For questions about testing and about what is missing. The repository has 208 test methods for the laptop side and 19 for the phone-side code; that is a count of the source, so run the suite before the talk if you want to quote a pass count. " +
			"Two checks keep the claims honest: every source file named for a concept must exist, and no concept marked as in use may point at code the running app never calls. The scheduler's replay is also checked against schedules worked by hand. " +
			"Not used at all: the Banker's algorithm, first, best and worst fit, and disk scheduling. Written and tested but not connected: the readers-writer lock and the block cache.",
		sources: "Test counts: [Fact]/[Theory] attributes counted in desktop/PhoneFusion.Tests (208) and @Test in the Android test sources (19) on 31 December 2026; the suite was not run for this deck. OsCatalogue.cs (the honesty checks, the replay check, the not-used list).",
	});
	const cw = (CW - 0.4) / 2;
	panel(s, MX, 1.9, cw, 4.75);
	T(s, "Checks", MX + 0.3, 2.05, cw - 0.6, 0.3, { fontSize: 16, bold: true });
	big(s, "208", "test methods, laptop side", MX + 0.3, 2.45, 2.6, { size: 40, gap: 0.8, lfs: 12.5, lh: 0.3 });
	big(s, "19", "test methods, phone-side code", MX + 3.0, 2.45, 2.6, { size: 40, gap: 0.8, lfs: 12.5, lh: 0.3 });
	M(s, "counted in the source; run the suite to quote a pass count", MX + 0.3, 3.68, cw - 0.6, 0.22, { fontSize: 10 });
	[
		"Every file named for a concept must exist.",
		"No concept marked \"in use\" may point at code the app never calls.",
		"The replay must reproduce schedules worked by hand: same averages, order and switch counts.",
		"Every file sent is compared by SHA-256 before it gets its final name.",
	].forEach((t, i) => T(s, t, MX + 0.3, 4.1 + i * 0.62, cw - 0.6, 0.6, { fontSize: 13, color: i < 4 ? K.text : K.muted }));
	const rx = MX + cw + 0.4;
	T(s, "Topics not used, and why", rx, 1.95, cw, 0.3, { fontSize: 16, bold: true });
	const nu = [
		["not used", K.muted, "Banker's algorithm", "needs each thread's maximum claim in advance"],
		["not used", K.muted, "First, best and worst fit", "one block size: nothing to fit"],
		["not used", K.muted, "Disk scheduling", "nothing here orders disk requests"],
		["not connected", K.amber, "Readers-writer lock", "written and tested; device pairing is not connected"],
		["replay only", K.amber, "Page replacement (FIFO, LRU, Clock)", "block cache with no feature using it"],
	];
	nu.forEach(([tag, col, a, b], i) => {
		const y = 2.4 + i * 0.86;
		panel(s, rx, y, cw, 0.74);
		chip(s, tag, col, rx + 0.18, y + 0.22, 1.5);
		T(s, a, rx + 1.85, y + 0.07, cw - 2.0, 0.3, { fontSize: 13.5, bold: true });
		T(s, b, rx + 1.85, y + 0.38, cw - 2.0, 0.3, { fontSize: 11.5, color: K.muted });
	});
}

// ---------------------------------------------------------------------------------------------
// Write the deck, give it its own theme colours, write the speaker script
// ---------------------------------------------------------------------------------------------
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
	const main = SCRIPT.filter((m) => m.seconds > 0);
	const total = main.reduce((a, m) => a + m.seconds, 0);
	const mmss = (t) => `${Math.floor(t / 60)}:${String(t % 60).padStart(2, "0")}`;
	let out = "# PhoneFusion: speaker script\n\n";
	out += `Generated by build-deck.js; edit the text there, not here. ${main.length} slides, ${mmss(total)} at the timings below (${WPM} words a minute), then ${SCRIPT.length - main.length} backup slides for questions.\n\n`;
	out += "The same text is in each slide's speaker notes. \"Sources\" says where every figure on the slide comes from.\n\n";
	out += "| # | Slide | Time | Running total |\n|---|---|---|---|\n";
	let run = 0;
	SCRIPT.forEach((m, i) => { run += m.seconds; out += `| ${i + 1} | ${m.label} | ${m.seconds ? m.seconds + " s" : "questions only"} | ${m.seconds ? mmss(run) : ""} |\n`; });
	out += "\n";
	SCRIPT.forEach((m, i) => {
		out += `## ${i + 1}. ${m.label}${m.seconds ? ` (${m.seconds} s)` : " (backup)"}\n\n`;
		if (m.title && m.title !== m.label) out += `On the slide: ${m.title}\n\n`;
		if (m.placeholder) out += "**This slide still carries a placeholder. See Sources.**\n\n";
		out += `${m.say}\n\n`;
		if (m.ask) out += `If asked: ${m.ask}\n\n`;
		if (m.sources) out += `Sources: ${m.sources}\n\n`;
	});
	fs.writeFileSync(SCRIPT_OUT, out, "utf8");
}

(async () => {
	await pres.writeFile({ fileName: OUT });
	await applyTheme(OUT);
	writeScript();
	console.log("wrote", OUT);
	console.log("wrote", SCRIPT_OUT);
})().catch((e) => { console.error(e); process.exit(1); });
