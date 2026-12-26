// KGS layout manager - owns the gridstack instance, the tab model,
// and localStorage persistence.
//
// model:  {tabs: [{name, widgets: [{id,type,fieldId,settings,x,y,w,h}]}]}
// the grid is single-instance: switching tabs serializes positions
// back into the model, empties the grid, rebuilds from the new tab.

const Layout = (() => {
  const LS_KEY = "kgs.layout.v2";

  let grid = null;
  let state = null;
  let active = 0;
  let fieldsMeta = {};          // fieldId -> {label,unit,source,prec}
  let nextId = 1;
  const live = new Map();       // widget id -> {model, bodyEl, itemEl}

  // ---- persistence ---------------------------------------------------

  function persist() {
    try {
      localStorage.setItem(LS_KEY, JSON.stringify({
        tabs: state.tabs, active
      }));
    } catch { }
  }

  function load() {
    try {
      const raw = localStorage.getItem(LS_KEY);
      if (!raw) return false;
      const j = JSON.parse(raw);
      if (!j || !Array.isArray(j.tabs) || !j.tabs.length) return false;
      state = { tabs: j.tabs };
      active = Math.min(j.active || 0, state.tabs.length - 1);
      // keep widget ids unique even for hand-edited storage
      for (const t of state.tabs)
        for (const w of t.widgets) {
          const m = /^w(\d+)$/.exec(w.id || "");
          if (m) nextId = Math.max(nextId, Number(m[1]) + 1);
        }
      return true;
    } catch { return false; }
  }

  function freshState() {
    state = {
      tabs: [{ name: "Main", widgets: [] }]
    };
    active = 0;
  }

  // ---- grid bridging ---------------------------------------------------

  // pull current grid positions back into the tab model
  function serializePositions() {
    const tab = state.tabs[active];
    for (const el of grid.el.querySelectorAll(".grid-stack-item")) {
      const node = el.gridstackNode;
      if (!node) continue;
      const w = tab.widgets.find(x => x.id === node.id);
      if (!w) continue;
      w.x = node.x; w.y = node.y; w.w = node.w; w.h = node.h;
    }
  }

  function buildWidget(model) {
    const impl = WidgetTypes[model.type];
    if (!impl) return;

    const item = document.createElement("div");
    item.className = "grid-stack-item";
    const body = buildWidgetDom(
      item, model, fieldsMeta[model.fieldId],
      () => removeWidget(model.id),
      persist);

    grid.addWidget(item, {
      x: model.x, y: model.y, w: model.w || impl.defaults.w,
      h: model.h || impl.defaults.h, id: model.id
    });
    live.set(model.id, {
      model, bodyEl: body, itemEl: item,
      titleEl: item.querySelector(".widget-title")
    });
  }

  function loadTab(i) {
    // tear down current
    for (const [id, w] of live) {
      const impl = WidgetTypes[w.model.type];
      if (impl) impl.destroy(w.bodyEl, w.model);
    }
    live.clear();
    grid.removeAll();

    const tab = state.tabs[i];
    for (const model of tab.widgets) buildWidget(model);
  }

  function switchTab(i, updateHash) {
    if (i === active && live.size) return;
    serializePositions();   // capture what the user arranged
    active = i;
    loadTab(i);
    renderTabbar();
    persist();
    if (updateHash !== false) writeHash();
    // redraw immediately with whatever the last snapshot was
    if (window.KGSLatest) updateWidgets(window.KGSLatest);
  }

  // ---- tabs ------------------------------------------------------------

  function tabFromHash() {
    const m = /[#&]tab=([^&]+)/.exec(location.hash || "");
    if (!m) return -1;
    const name = decodeURIComponent(m[1]);
    return state.tabs.findIndex(t => t.name === name);
  }

  function writeHash() {
    const name = state.tabs[active].name;
    history.replaceState(null, "", "#tab=" + encodeURIComponent(name));
  }

  function renderTabbar() {
    const bar = document.getElementById("tabbar");
    const addBtn = document.getElementById("tab-add");
    // remove old tab buttons (keep add button + spacer + widget-add)
    for (const el of [...bar.querySelectorAll(".tab:not(.tab-add)")])
      el.remove();

    state.tabs.forEach((t, i) => {
      const b = document.createElement("button");
      b.className = "tab" + (i === active ? " tab-active" : "");
      b.title = "double-click to rename";

      const label = document.createElement("span");
      label.textContent = t.name;
      b.appendChild(label);

      if (state.tabs.length > 1) {
        const x = document.createElement("span");
        x.className = "tab-x";
        x.innerHTML = "&times;";
        x.title = "delete tab";
        x.addEventListener("click", e => {
          e.stopPropagation();
          deleteTab(i);
        });
        b.appendChild(x);
      }

      b.addEventListener("click", () => switchTab(i));
      b.addEventListener("dblclick", () => renameTab(i));
      bar.insertBefore(b, addBtn);
    });
  }

  function deleteTab(i) {
    const t = state.tabs[i];
    if (!confirm("delete tab \"" + t.name + "\" with its "
      + t.widgets.length + " widgets?")) return;
    state.tabs.splice(i, 1);
    if (i < active) active--;   // indices shift left
    if (active >= state.tabs.length) active = state.tabs.length - 1;
    // loadTab tears down the live widgets itself; only needed when
    // the visible tab is affected
    if (i === active) loadTab(active);
    renderTabbar();
    persist();
    writeHash();
  }

  function addTab() {
    const name = prompt("tab name:", "Tab " + (state.tabs.length + 1));
    if (!name) return;
    serializePositions();
    state.tabs.push({ name, widgets: [] });
    active = state.tabs.length - 1;
    loadTab(active);
    renderTabbar();
    persist();
    writeHash();
  }

  function renameTab(i) {
    const t = state.tabs[i];
    const name = prompt("rename tab:", t.name);
    if (!name || name === t.name) return;
    t.name = name;
    renderTabbar();
    persist();
    writeHash();
  }

  // ---- widgets -----------------------------------------------------------

  function addWidget(type, fieldId, extraSettings) {
    const impl = WidgetTypes[type];
    if (!impl) return;
    const model = {
      id: "w" + nextId++,
      type,
      fieldId: fieldId || "",
      settings: Object.assign({}, extraSettings || {}),
      x: 0, y: 0,
      w: impl.defaults.w, h: impl.defaults.h
    };
    state.tabs[active].widgets.push(model);
    buildWidget(model);   // gridstack auto-places when x/y collide? no -
    // x:0,y:0 with float off pushes others down; acceptable for v1
    persist();
    if (window.KGSLatest) {
      const w = live.get(model.id);
      if (w) WidgetTypes[type].update(w.bodyEl, model, window.KGSLatest);
    }
  }

  function removeWidget(id) {
    const w = live.get(id);
    if (w) {
      const impl = WidgetTypes[w.model.type];
      if (impl) impl.destroy(w.bodyEl, w.model);
      grid.removeWidget(w.itemEl);
      live.delete(id);
    }
    const tab = state.tabs[active];
    tab.widgets = tab.widgets.filter(x => x.id !== id);
    persist();
  }

  // per-poll distribution: every visible widget gets the snapshot
  function updateWidgets(snap) {
    for (const [, w] of live) {
      const impl = WidgetTypes[w.model.type];
      if (impl) {
        try { impl.update(w.bodyEl, w.model, snap); }
        catch (e) { /* one bad widget must not kill the rest */ }
      }
    }
  }

  // first-run migration: populate Main with the Phase-1 experience -
  // one status widget plus a readout per available field
  function autopopulate(fields) {
    const tab = state.tabs[active];
    if (tab.widgets.length || !fields || !fields.length) return;
    addWidget("status", "");
    let x = 4, y = 0;
    for (const f of fields) {
      const impl = WidgetTypes.readout;
      if (x + impl.defaults.w > 12) { x = 0; y += impl.defaults.h; }
      const model = {
        id: "w" + nextId++,
        type: "readout", fieldId: f.id, settings: {},
        x, y, w: impl.defaults.w, h: impl.defaults.h
      };
      tab.widgets.push(model);
      buildWidget(model);
      x += impl.defaults.w;
    }
    persist();
  }

  // ---- boot --------------------------------------------------------------

  function init() {
    grid = GridStack.init({
      column: 12,
      cellHeight: 64,
      margin: 8,
      float: false,
      handle: ".widget-header",
      animate: true
    }, document.getElementById("grid"));

    const hadSave = load();
    if (!hadSave) freshState();

    // explicit tab in the URL wins over the persisted active index
    const hi = tabFromHash();
    if (hi >= 0) active = hi;

    loadTab(active);
    renderTabbar();
    writeHash();

    grid.on("change", () => { serializePositions(); persist(); });

    document.getElementById("tab-add").addEventListener("click", addTab);

    return { hadSave };
  }

  return {
    init,
    addWidget,
    removeWidget,
    updateWidgets,
    autopopulate,
    setFieldsMeta(list) {
      for (const f of list || []) {
        fieldsMeta[f.id] = f;
        if (f.key) fieldsMeta[f.key] = f;
      }
      // titles are chosen at build time - refreshed here once real
      // metadata arrives so restored widgets show proper labels;
      // computed through the type's own title() so composite
      // widgets (xy relation plots) keep their format
      for (const [, w] of live) {
        const meta = fieldsMeta[w.model.fieldId];
        const impl = WidgetTypes[w.model.type];
        if (meta && impl && w.titleEl) {
          const t = impl.title(w.model, meta);
          if (w.titleEl.textContent !== t) w.titleEl.textContent = t;
        }
      }
    },
    fieldsMeta: () => fieldsMeta
  };
})();
