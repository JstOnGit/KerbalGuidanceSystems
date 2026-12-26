// KGS unit conversion - linear conversions out = v * factor + offset,
// keyed by the field's native unit. Widgets store the raw native
// values in their histories and convert only at render time, so
// switching units never corrupts accumulated data.

const KGSUnits = (() => {
  // per native unit: list of targets (first entry is always the
  // native identity)
  const table = {
    "m": [
      { unit: "m", factor: 1, offset: 0 },
      { unit: "km", factor: 0.001, offset: 0 },
      { unit: "ft", factor: 3.28084, offset: 0 }
    ],
    "K": [
      { unit: "K", factor: 1, offset: 0 },
      { unit: "°C", factor: 1, offset: -273.15 },
      { unit: "°F", factor: 1.8, offset: -459.67 }
    ],
    "kPa": [
      { unit: "kPa", factor: 1, offset: 0 },
      { unit: "hPa", factor: 10, offset: 0 },
      { unit: "atm", factor: 1 / 101.325, offset: 0 },
      { unit: "bar", factor: 0.01, offset: 0 }
    ],
    "g": [
      { unit: "g", factor: 1, offset: 0 },
      { unit: "m/s²", factor: 9.81, offset: 0 }
    ],
    "m/s^2": [
      { unit: "m/s^2", factor: 1, offset: 0 },
      { unit: "g", factor: 1 / 9.81, offset: 0 }
    ],
    // the gravimeter reports with the caret form, the accelerometer
    // in g - keep both spellings mapped
    "m/s²": [
      { unit: "m/s²", factor: 1, offset: 0 },
      { unit: "g", factor: 1 / 9.81, offset: 0 }
    ]
  };

  function targets(nativeUnit) {
    return table[nativeUnit] || null;
  }

  function convert(nativeUnit, targetUnit, v) {
    const list = table[nativeUnit];
    if (!list) return v;
    const t = list.find(x => x.unit === targetUnit);
    if (!t) return v;
    return v * t.factor + t.offset;
  }

  // sensible decimals for a converted value: shrink-scaling factors
  // (m -> km) need extra digits, upscale conversions fewer
  function decimals(nativeUnit, targetUnit, basePrec) {
    const list = table[nativeUnit];
    if (!list) return basePrec;
    const t = list.find(x => x.unit === targetUnit);
    if (!t) return basePrec;
    let d = basePrec;
    if (t.factor < 1) d += Math.ceil(-Math.log10(t.factor));
    else if (t.factor >= 100) d = Math.max(0, d - 2);
    else if (t.factor >= 10) d = Math.max(0, d - 1);
    return Math.min(d, 8);
  }

  // build a small unit <select> for a widget header. nativeUnit may
  // be unknown at build time - call setNativeUnit later (idempotent).
  // selection persists in model.settings.unit.
  function makeSelect(model, onChange) {
    const sel = document.createElement("select");
    sel.className = "w-unit";
    sel.style.display = "none";
    sel.addEventListener("mousedown", e => e.stopPropagation());
    sel.addEventListener("change", () => {
      model.settings.unit = sel.value;
      onChange();
    });

    sel.setNativeUnit = function (nativeUnit) {
      if (sel.dataset.native === nativeUnit) return;
      sel.dataset.native = nativeUnit;
      sel.innerHTML = "";
      const list = targets(nativeUnit);
      if (!list || list.length < 2) { sel.style.display = "none"; return; }
      for (const t of list) {
        const o = document.createElement("option");
        o.value = t.unit;
        o.textContent = t.unit;
        sel.appendChild(o);
      }
      sel.value = model.settings.unit || nativeUnit;
      sel.style.display = "";
    };

    return sel;
  }

  return { targets, convert, decimals, makeSelect };
})();
