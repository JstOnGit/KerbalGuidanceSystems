// KGS widget registry - each type knows how to build its body dom,
// redraw from a telemetry snapshot, and clean up.
//
// interface per type:
//   defaults: {w, h}              gridstack units (12-col grid)
//   title(model, meta)            header label
//   build(body, model)            initial dom; per-instance state is
//                                 stashed on model._live (never persisted)
//   update(body, model, snap)     per-poll redraw
//   destroy(body, model)          cleanup on widget removal
//   headerExtra(head, model, fn)  optional extra header control
//
// UNIT CONVERSION: readout/chart/dial convert at render time only -
// histories always keep the native values. The unit <select> itself
// is created generically in buildWidgetDom (body.unitSelect) and
// filled when the native unit becomes known.

const WidgetTypes = {

  // ---- numeric readout ---------------------------------------------
  readout: {
    defaults: { w: 3, h: 2 },
    title: (model, meta) => meta ? meta.label : model.fieldId,
    build(body, model) {
      body.innerHTML =
        '<div class="r-value-row"><span class="r-value">--</span>' +
        '<span class="r-unit"></span></div>' +
        '<div class="r-source"></div>';
    },
    update(body, model, snap) {
      const f = snap && findField(snap, model.fieldId);
      const valueEl = body.querySelector(".r-value");
      const unitEl = body.querySelector(".r-unit");
      const srcEl = body.querySelector(".r-source");
      if (f) {
        if (body.unitSelect) body.unitSelect.setNativeUnit(f.unit || "");
        srcEl.textContent = f.source || "";
        const target = model.settings.unit || f.unit || "";
        unitEl.textContent = target;
        if (f.state === "active") {
          const v = KGSUnits.convert(f.unit, target, f.value);
          valueEl.textContent = v.toFixed(
            KGSUnits.decimals(f.unit, target, f.prec ?? 1));
          body.classList.remove("off");
          return;
        }
      }
      valueEl.textContent = "--";
      body.classList.add("off");
    },
    destroy() { }
  },

  // ---- analog dial ---------------------------------------------------
  dial: {
    defaults: { w: 3, h: 3 },
    title: (model, meta) => meta ? meta.label : model.fieldId,
    build(body, model) {
      body.classList.add("dial-body");
      const canvas = document.createElement("canvas");
      canvas.className = "dial-canvas";
      body.appendChild(canvas);
      const live = model._live = {
        canvas,
        min: null, max: null,     // auto-ranging, converted units
        value: null, unit: "", prec: 1, off: true
      };
      live.ro = new ResizeObserver(() => drawDial(live));
      live.ro.observe(canvas);
    },
    update(body, model, snap) {
      const live = model._live;
      if (!live) return;
      const f = snap && findField(snap, model.fieldId);
      if (f) {
        if (body.unitSelect) body.unitSelect.setNativeUnit(f.unit || "");
        const target = model.settings.unit || f.unit || "";
        live.unit = target;
        live.prec = KGSUnits.decimals(f.unit, target, f.prec ?? 1);
        if (f.state === "active") {
          const v = KGSUnits.convert(f.unit, target, f.value);
          live.value = v;
          live.off = false;
          // auto-range: expand to fit, 10% padding on both ends
          if (live.min === null || v < live.min) live.min = v;
          if (live.max === null || v > live.max) live.max = v;
          drawDial(live);
          return;
        }
      }
      live.off = true;
      drawDial(live);
    },
    destroy(body, model) {
      const live = model._live;
      if (live && live.ro) live.ro.disconnect();
      model._live = null;
    }
  },

  // ---- time-series chart (uPlot) ------------------------------------
  chart: {
    defaults: { w: 6, h: 4 },
    title: (model, meta) => meta ? meta.label : model.fieldId,
    build(body, model) {
      body.classList.add("chart-body");
      const holder = document.createElement("div");
      holder.className = "chart-holder";
      body.appendChild(holder);

      const live = model._live = {
        buf: [],            // [tSec, nativeValue] pairs
        holder,
        u: null,
        now: 0,
        window: model.settings.window || 60
      };

      const mk = () => {
        if (live.u) { live.u.destroy(); live.u = null; }
        const rect = holder.getBoundingClientRect();
        if (rect.width < 40 || rect.height < 30) return;
        live.u = new uPlot({
          width: Math.floor(rect.width),
          height: Math.floor(rect.height),
          padding: [8, 8, 0, 0],
          scales: { x: { time: false } },
          axes: [
            {
              stroke: "#6b7f8f",
              grid: { stroke: "#1c2937", width: 1 },
              ticks: { stroke: "#22303d" },
              font: "10px Consolas, monospace",
              values: (u, splits) => splits.map(v =>
                "-" + Math.max(0, Math.round(live.now - v)) + "s")
            },
            {
              stroke: "#6b7f8f",
              grid: { stroke: "#1c2937", width: 1 },
              ticks: { stroke: "#22303d" },
              font: "10px Consolas, monospace",
              size: 52
            }
          ],
          series: [
            {},
            { stroke: "#4ad4c2", width: 1.5, points: { show: false } }
          ],
          legend: { show: false },
          cursor: { show: false }
        }, [[], []], holder);
      };
      requestAnimationFrame(mk);

      live.ro = new ResizeObserver(() => {
        if (!live.u) { mk(); return; }
        const rect = holder.getBoundingClientRect();
        if (rect.width >= 40 && rect.height >= 30)
          live.u.setSize({ width: Math.floor(rect.width), height: Math.floor(rect.height) });
      });
      live.ro.observe(holder);
    },
    update(body, model, snap) {
      const live = model._live;
      if (!live) return;
      const f = snap && findField(snap, model.fieldId);
      const now = snap && snap._t ? snap._t : Date.now() / 1000;

      if (f && body.unitSelect) body.unitSelect.setNativeUnit(f.unit || "");

      if (f && f.state === "active" && typeof f.value === "number")
        live.buf.push([now, f.value]);

      const cutoff = now - live.window - 5;
      while (live.buf.length && live.buf[0][0] < cutoff) live.buf.shift();

      if (!live.u) return;
      live.now = now;

      const target = f ? (model.settings.unit || f.unit || "") : "";
      const xs = [], ys = [];
      for (const [t, v] of live.buf) {
        if (now - t <= live.window) {
          xs.push(t);
          ys.push(f ? KGSUnits.convert(f.unit, target, v) : v);
        }
      }
      live.u.setData([xs, ys]);
      live.u.setScale("x", { min: now - live.window, max: now });
    },
    destroy(body, model) {
      const live = model._live;
      if (!live) return;
      if (live.ro) live.ro.disconnect();
      if (live.u) live.u.destroy();
      model._live = null;
    },
    headerExtra(head, model, onChange) {
      const sel = document.createElement("select");
      sel.className = "w-window";
      for (const s of [30, 60, 300]) {
        const o = document.createElement("option");
        o.value = String(s);
        o.textContent = s + "s";
        sel.appendChild(o);
      }
      sel.value = String(model.settings.window || 60);
      sel.addEventListener("change", () => {
        model.settings.window = Number(sel.value);
        if (model._live) model._live.window = model.settings.window;
        onChange();
      });
      sel.addEventListener("mousedown", e => e.stopPropagation());
      return sel;
    }
  },

  // ---- xy relation plot ---------------------------------------------
  // plots one field against another: model.settings.xField is the
  // horizontal axis, model.fieldId the vertical. Points accumulate
  // in acquisition order but are drawn sorted by x (uPlot needs
  // ascending x); buffer capped. Units: axes stay native.
  xyplot: {
    defaults: { w: 6, h: 4 },
    title: (model, meta) => {
      const ym = meta ? meta.label : model.fieldId;
      const xm = model.settings.xLabel || model.settings.xField;
      return ym + " vs " + xm;
    },
    build(body, model) {
      body.classList.add("chart-body");
      const holder = document.createElement("div");
      holder.className = "chart-holder";
      body.appendChild(holder);

      const live = model._live = {
        buf: [],            // [xNative, yNative]
        holder,
        u: null,
        labeled: false
      };

      const mk = () => {
        if (live.u) { live.u.destroy(); live.u = null; }
        const rect = holder.getBoundingClientRect();
        if (rect.width < 40 || rect.height < 30) return;
        live.u = new uPlot(xyOpts(model, rect), [[], []], holder);
      };
      requestAnimationFrame(mk);

      live.ro = new ResizeObserver(() => {
        if (!live.u) { mk(); return; }
        const rect = holder.getBoundingClientRect();
        if (rect.width >= 40 && rect.height >= 30)
          live.u.setSize({ width: Math.floor(rect.width), height: Math.floor(rect.height) });
      });
      live.ro.observe(holder);
    },
    update(body, model, snap) {
      const live = model._live;
      if (!live) return;
      const fy = snap && findField(snap, model.fieldId);
      const fx = snap && findField(snap, model.settings.xField);

      // once both metas are known, rebuild once with proper axis
      // labels (cheap, happens a second after creation)
      if (!live.labeled && fx && fy && live.u) {
        live.labeled = true;
        const rect = live.holder.getBoundingClientRect();
        live.u.destroy();
        live.u = new uPlot(xyOpts(model, rect, fx, fy), [[], []], live.holder);
      }

      if (fx && fy && fx.state === "active" && fy.state === "active"
          && typeof fx.value === "number" && typeof fy.value === "number") {
        live.buf.push([fx.value, fy.value]);
        if (live.buf.length > 1500) live.buf.shift();
      }

      if (!live.u) return;
      const pts = live.buf.slice().sort((a, b) => a[0] - b[0]);
      live.u.setData([pts.map(p => p[0]), pts.map(p => p[1])]);
    },
    destroy(body, model) {
      const live = model._live;
      if (!live) return;
      if (live.ro) live.ro.disconnect();
      if (live.u) live.u.destroy();
      model._live = null;
    },
    headerExtra(head, model, onChange) {
      const b = document.createElement("button");
      b.className = "w-clear";
      b.textContent = "clear";
      b.title = "clear accumulated points";
      b.addEventListener("click", () => {
        if (model._live) model._live.buf = [];
      });
      b.addEventListener("mousedown", e => e.stopPropagation());
      return b;
    }
  },

  // ---- vessel status text -------------------------------------------
  status: {
    defaults: { w: 4, h: 2 },
    title: () => "vessel status",
    build(body, model) {
      body.innerHTML =
        '<div class="s-name">--</div>' +
        '<div class="s-meta">--</div>' +
        '<div class="s-link">--</div>';
    },
    update(body, model, snap) {
      const nameEl = body.querySelector(".s-name");
      const metaEl = body.querySelector(".s-meta");
      const linkEl = body.querySelector(".s-link");
      const v = snap && snap.vessel;
      nameEl.textContent = v ? v.name : "no vessel";
      metaEl.textContent = v ? (v.body + "  ·  " + v.situation) : "";
      if (!snap || snap.status === "novessel") {
        linkEl.textContent = "no vessel"; linkEl.className = "s-link off";
      } else if (snap.status === "nolink") {
        linkEl.textContent = "no commnet link"; linkEl.className = "s-link warn";
      } else {
        linkEl.textContent = "linked" +
          (snap.hz > 0 ? "  ·  " + snap.hz.toFixed(1) + " Hz" : "");
        linkEl.className = "s-link live";
      }
    },
    destroy() { }
  }
};

// uPlot options for the xy relation plot; axis labels appear once
// field metadata is known
function xyOpts(model, rect, fx, fy) {
  const font = "10px Consolas, monospace";
  const axisStyle = {
    stroke: "#6b7f8f",
    grid: { stroke: "#1c2937", width: 1 },
    ticks: { stroke: "#22303d" },
    font
  };
  return {
    width: Math.floor(rect.width),
    height: Math.floor(rect.height),
    padding: [8, 8, 0, 0],
    scales: { x: { time: false } },
    axes: [
      Object.assign({}, axisStyle, fx ? {
        label: fx.label + (fx.unit ? " (" + fx.unit + ")" : ""),
        labelFont: font, labelSize: 14
      } : {}),
      Object.assign({}, axisStyle, {
        size: 52
      }, fy ? {
        label: fy.label + (fy.unit ? " (" + fy.unit + ")" : ""),
        labelFont: font, labelSize: 14, labelGap: 4
      } : {})
    ],
    series: [
      {},
      { stroke: "#4ad4c2", width: 1, points: { show: true, size: 3, stroke: "#4ad4c2" } }
    ],
    legend: { show: false },
    cursor: { show: false }
  };
}

// ---- analog dial rendering ------------------------------------------
// classic 270-degree sweep gauge: min at lower left, max lower right,
// needle over the top. auto-ranged from observed values with padding.
function drawDial(live) {
  const canvas = live.canvas;
  const rect = canvas.getBoundingClientRect();
  if (rect.width < 20 || rect.height < 20) return;
  const dpr = window.devicePixelRatio || 1;
  canvas.width = Math.floor(rect.width * dpr);
  canvas.height = Math.floor(rect.height * dpr);
  const ctx = canvas.getContext("2d");
  ctx.scale(dpr, dpr);
  ctx.clearRect(0, 0, rect.width, rect.height);

  const w = rect.width, h = rect.height;
  const cx = w / 2;
  const cy = h * 0.62;                  // center low: arc dominates
  const radius = Math.min(w / 2, h * 0.62) - 10;
  if (radius < 12) return;

  const a0 = Math.PI * 0.75;            // 135 deg (lower left)
  const sweep = Math.PI * 1.5;          // 270 degrees

  // range with padding
  let lo = live.min === null ? 0 : live.min;
  let hi = live.max === null ? 1 : live.max;
  if (hi - lo < 1e-9) { lo -= 0.5; hi += 0.5; }
  const pad = (hi - lo) * 0.1;
  lo -= pad; hi += pad;
  const frac = live.off || live.value === null ? 0
    : Math.max(0, Math.min(1, (live.value - lo) / (hi - lo)));

  const accent = live.off ? "#6b7f8f" : "#4ad4c2";
  const dim = "#3a4a58";

  // track arc
  ctx.lineWidth = 3;
  ctx.strokeStyle = "#22303d";
  ctx.beginPath();
  ctx.arc(cx, cy, radius, a0, a0 + sweep);
  ctx.stroke();

  // value arc
  if (!live.off && frac > 0) {
    ctx.strokeStyle = accent;
    ctx.beginPath();
    ctx.arc(cx, cy, radius, a0, a0 + sweep * frac);
    ctx.stroke();
  }

  // ticks: 5 majors with labels
  ctx.font = "9px Consolas, monospace";
  ctx.fillStyle = "#6b7f8f";
  ctx.textAlign = "center";
  ctx.textBaseline = "middle";
  for (let i = 0; i <= 4; i++) {
    const f = i / 4;
    const a = a0 + sweep * f;
    const x1 = cx + Math.cos(a) * (radius - 5);
    const y1 = cy + Math.sin(a) * (radius - 5);
    const x2 = cx + Math.cos(a) * (radius + 1);
    const y2 = cy + Math.sin(a) * (radius + 1);
    ctx.strokeStyle = dim;
    ctx.lineWidth = 1.5;
    ctx.beginPath();
    ctx.moveTo(x1, y1);
    ctx.lineTo(x2, y2);
    ctx.stroke();
    const lx = cx + Math.cos(a) * (radius - 14);
    const ly = cy + Math.sin(a) * (radius - 14);
    const tickVal = lo + (hi - lo) * f;
    ctx.fillText(formatTick(tickVal), lx, ly);
  }

  // needle
  if (!live.off) {
    const a = a0 + sweep * frac;
    ctx.strokeStyle = accent;
    ctx.lineWidth = 2;
    ctx.beginPath();
    ctx.moveTo(cx - Math.cos(a) * radius * 0.12, cy - Math.sin(a) * radius * 0.12);
    ctx.lineTo(cx + Math.cos(a) * radius * 0.82, cy + Math.sin(a) * radius * 0.82);
    ctx.stroke();
    ctx.fillStyle = accent;
    ctx.beginPath();
    ctx.arc(cx, cy, 2.5, 0, Math.PI * 2);
    ctx.fill();
  }

  // digital readout below the pivot
  ctx.font = "13px Consolas, monospace";
  ctx.fillStyle = live.off ? "#6b7f8f" : "#d7e3ee";
  const txt = live.off || live.value === null
    ? "--" : live.value.toFixed(live.prec) + " " + live.unit;
  ctx.fillText(txt, cx, Math.min(h - 8, cy + radius * 0.45));
}

function formatTick(v) {
  const a = Math.abs(v);
  if (a >= 1000) return v.toFixed(0);
  if (a >= 100) return v.toFixed(0);
  if (a >= 10) return v.toFixed(0);
  if (a >= 1) return v.toFixed(1);
  return v.toFixed(2);
}

// resolves by per-part id OR by logical instrument key - ids start
// with "kgs." and keys look like "sensor.thermometer" so one matcher
// covers both; key-bound widgets are vessel-independent and simply
// resolve to the first matching instrument on the current vessel
function findField(snap, idOrKey) {
  if (!snap || !snap.fields) return null;
  for (const f of snap.fields)
    if (f.id === idOrKey || f.key === idOrKey) return f;
  return null;
}

// builds the widget chrome (header + body) inside a grid-stack-item;
// returns the body element. onRemove / onSettingChanged callbacks wire
// persistence. numeric field widgets get a unit <select> in the
// header - hidden until the field's native unit is known.
function buildWidgetDom(itemEl, model, meta, onRemove, onSettingChanged) {
  const impl = WidgetTypes[model.type];
  const content = document.createElement("div");
  content.className = "grid-stack-item-content widget widget-" + model.type;

  const head = document.createElement("div");
  head.className = "widget-header";
  const title = document.createElement("span");
  title.className = "widget-title";
  title.textContent = impl.title(model, meta);
  head.appendChild(title);

  if (impl.headerExtra) {
    const extra = impl.headerExtra(head, model, onSettingChanged);
    if (extra) head.appendChild(extra);
  }

  const body = document.createElement("div");
  body.className = "widget-body";

  // unit conversion selector for single-field numeric widgets
  if (model.fieldId && (model.type === "readout"
      || model.type === "chart" || model.type === "dial")) {
    const sel = KGSUnits.makeSelect(model, onSettingChanged);
    body.unitSelect = sel;
    head.appendChild(sel);
  }

  const rm = document.createElement("button");
  rm.className = "w-remove";
  rm.innerHTML = "&times;";
  rm.title = "remove widget";
  rm.addEventListener("click", onRemove);
  rm.addEventListener("mousedown", e => e.stopPropagation());
  head.appendChild(rm);

  content.appendChild(head);
  content.appendChild(body);
  itemEl.appendChild(content);

  impl.build(body, model);
  return body;
}
