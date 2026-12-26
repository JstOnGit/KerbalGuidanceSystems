// KGS dashboard - polls /api/telemetry and distributes each snapshot
// to the widget layout. Phase 2: configurable widget grid.

const conn = document.getElementById("conn");

function setConn(cls, text) {
  conn.className = "conn " + cls;
  conn.textContent = text;
}

// next poll delay follows the server's effective frame time so the
// dashboard never outruns the bandwidth-limited telemetry stream
function pollDelay(snapshot) {
  if (snapshot && snapshot.rate > 0)
    return Math.min(10000, Math.max(20, snapshot.rate * 1000 * 0.95));
  return 500; // no link / no data: slow heartbeat
}

let autopopulated = false;

async function poll() {
  let snapshot = null;
  try {
    const r = await fetch("/api/telemetry", { cache: "no-store" });
    if (!r.ok) throw 0;
    snapshot = await r.json();
    snapshot._t = Date.now() / 1000;   // local arrival time for charts
    window.KGSLatest = snapshot;

    // snapshot fields carry label/unit/source - keeps widget titles
    // correct even before the picker is ever opened
    Layout.setFieldsMeta(snapshot.fields);

    if (snapshot.status === "ok") setConn("conn-live", "LINKED");
    else if (snapshot.status === "nolink") setConn("conn-warn", "NO COMMNET LINK");
    else setConn("conn-warn", "NO VESSEL");

    document.getElementById("rate-effective").textContent =
      snapshot.hz > 0 ? "eff. " + snapshot.hz.toFixed(1) + " Hz" : "";

    // first contact with actual fields seeds the default layout
    if (!autopopulated && !boot.hadSave) {
      autopopulated = true;
      Layout.autopopulate(snapshot.fields.map(f =>
      Object.assign({}, f, { id: f.key || f.id })));
    }

    Layout.updateWidgets(snapshot);
  } catch {
    setConn("conn-down", "SERVER OFFLINE");
  }
  setTimeout(poll, pollDelay(snapshot));
}

// ---- update-rate selection ------------------------------------------

const rateSelect = document.getElementById("rate-select");

async function syncRate() {
  try {
    const r = await fetch("/api/rate", { cache: "no-store" });
    if (!r.ok) return;
    const j = await r.json();
    if (![...rateSelect.options].some(o => o.value === String(j.hz))) {
      const o = document.createElement("option");
      o.value = String(j.hz);
      o.textContent = j.hz + " Hz";
      rateSelect.appendChild(o);
    }
    rateSelect.value = String(j.hz);
  } catch { }
}

rateSelect.addEventListener("change", async () => {
  try {
    await fetch("/api/rate?hz=" + encodeURIComponent(rateSelect.value),
      { cache: "no-store" });
  } catch { }
});

// ---- field picker -----------------------------------------------------

const picker = document.getElementById("picker");
const pickerFields = document.getElementById("picker-fields");

async function openPicker() {
  picker.classList.remove("hidden");
  pickerFields.innerHTML = '<div class="picker-loading">loading...</div>';
  try {
    // the catalog is vessel-independent: all widget types are always
    // offered so layouts can be arranged with no vessel or no link
    const r = await fetch("/api/catalog", { cache: "no-store" });
    if (!r.ok) throw 0;
    const fields = await r.json();
    Layout.setFieldsMeta(fields);
    pickerFields.innerHTML = "";
    if (!fields.length) {
      pickerFields.innerHTML =
        '<div class="picker-loading">no fields - is a vessel active?</div>';
      return;
    }
    // relation-plot axis selectors offer every numeric field
    for (const sel of [xyY, xyX]) {
      sel.innerHTML = "";
      for (const f of fields) {
        const o = document.createElement("option");
        o.value = f.key;
        o.textContent = f.label + (f.source ? " (" + f.source + ")" : "");
        o.dataset.label = f.label;
        sel.appendChild(o);
      }
    }
    if (xyX.options.length > 1) xyX.selectedIndex = 1;
    for (const f of fields) {
      const row = document.createElement("div");
      row.className = "picker-row";

      const name = document.createElement("span");
      name.className = "picker-name";
      name.textContent = f.label
        + (f.source ? "  -  " + f.source : "")
        + (f.unit ? "  (" + f.unit + ")" : "");
      row.appendChild(name);

      for (const type of ["readout", "chart", "dial"]) {
        const b = document.createElement("button");
        b.textContent = "+ " + type;
        b.dataset.type = type;
        b.dataset.field = f.key;
        row.appendChild(b);
      }
      pickerFields.appendChild(row);
    }
  } catch {
    pickerFields.innerHTML =
      '<div class="picker-loading">server offline</div>';
  }
}

picker.addEventListener("click", e => {
  // click on the dim background closes; clicks inside the box don't
  if (e.target === picker) picker.classList.add("hidden");
});
document.getElementById("picker-close").addEventListener("click",
  () => picker.classList.add("hidden"));
document.getElementById("widget-add").addEventListener("click", openPicker);

// delegate "+ readout" / "+ chart" / "+ dial" / "+ status" buttons
picker.addEventListener("click", e => {
  const b = e.target.closest("button[data-type]");
  if (!b) return;
  Layout.addWidget(b.dataset.type, b.dataset.field);
  picker.classList.add("hidden");
});

// relation plot: y field is the widget's own fieldId, x goes into
// settings (xLabel rides along so titles survive without metadata)
const xyY = document.getElementById("xy-y");
const xyX = document.getElementById("xy-x");
document.getElementById("xy-add").addEventListener("click", () => {
  if (!xyY.value || !xyX.value) return;
  const xLabel = xyX.selectedOptions.length
    ? xyX.selectedOptions[0].textContent : xyX.value;
  Layout.addWidget("xyplot", xyY.value, { xField: xyX.value, xLabel });
  picker.classList.add("hidden");
});

// ---- boot ---------------------------------------------------------------

const boot = Layout.init();
syncRate();
poll();
