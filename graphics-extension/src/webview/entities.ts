import { EntityAsset, EntityExport, EntityField, EntityInstance, EntitySize, EntityType, EntityValueText } from '../shared/assets.js';
import { EntityScene, HostMessage, SceneImage } from '../shared/protocol.js';
import { GraphicsSystem } from '../shared/system.js';
import {
  Banner, Choice, LiveToggle, StatusBar, button, checkbox, clamp, el, loadState, post, saveState, selectBox, separator, start, textInput, typing
} from './common.js';
import { ZoomCanvas, accent, grid, onPointer, outline } from './render.js';

/**
 * The entity editor: entities placed on the map or screen the file names, each
 * drawn as its type's metasprite (or a labelled box). Types, fields and the ROM
 * layout are the file's own; the size of the export is shown as it changes.
 */

type Tool = 'select' | 'place';

const state = loadState({ tool: 'select' as Tool, type: 0, zoom: 2, grid: true, selected: -1 });

let system: GraphicsSystem | undefined;
let asset: EntityAsset | undefined;
let scene: EntityScene = { sprites: {}, metasprites: [], errors: [] };
const images = new Map<string, HTMLImageElement>();
let background: HTMLImageElement | undefined;
let size: { size?: EntitySize; error?: string } = {};
let drag: { index: number; dx: number; dy: number; moved: boolean } | undefined;

const app = document.getElementById('app')!;
const banner = new Banner();
const status = new StatusBar();
const live = new LiveToggle();
let canvas: ZoomCanvas;
let tools: Choice<Tool>;
let side: HTMLElement;
let typeSelect: HTMLSelectElement;
const sizeLine = el('div', { className: 'stats' });

function save(): void {
  saveState(state);
}

function edit(label: string, change: (a: EntityAsset) => void): void {
  if (!asset) return;
  const copy = JSON.parse(JSON.stringify(asset)) as EntityAsset;
  change(copy);
  asset = copy;
  renderAll();
  post({ type: 'edit', label, asset: copy });
}

function gridStep(): number {
  return Math.max(1, asset?.export?.grid ?? 1);
}

function snap(value: number): number {
  const step = gridStep();
  return Math.max(0, Math.round(value / step) * step);
}

/** A number when the text is one, else the text (a value name or a symbol); undefined when empty. */
function parseValue(text: string): EntityValueText | undefined {
  const t = text.trim();
  if (!t) return undefined;
  return /^-?\d+$/.test(t) ? Number(t) : t;
}

function list(text: string): string[] {
  return text.split(',').map(s => s.trim()).filter(s => s.length > 0);
}

// ---------------------------------------------------------------- drawing

function spriteOf(entity: EntityInstance): { image: HTMLImageElement; info: SceneImage } | undefined {
  const type = asset?.types.find(t => t.name === entity.type);
  const name = type?.metasprite;
  const info = name ? scene.sprites[name] : undefined;
  const image = name ? images.get(name) : undefined;
  return info && image ? { image, info } : undefined;
}

/** The rectangle an entity covers, in picture pixels. */
function boxOf(entity: EntityInstance): { x: number; y: number; width: number; height: number } {
  const sprite = spriteOf(entity);
  if (sprite) {
    return { x: entity.x - sprite.info.originX, y: entity.y - sprite.info.originY, width: sprite.info.width, height: sprite.info.height };
  }
  return { x: entity.x, y: entity.y, width: 16, height: 16 };
}

function pictureSize(): { width: number; height: number } {
  let width = scene.background?.width ?? 256;
  let height = scene.background?.height ?? 240;
  for (const entity of asset?.entities ?? []) {
    const box = boxOf(entity);
    width = Math.max(width, box.x + box.width + 16);
    height = Math.max(height, box.y + box.height + 16);
  }
  return { width, height };
}

function drawOverlay(ctx: CanvasRenderingContext2D, zoom: number): void {
  if (!asset) return;
  ctx.imageSmoothingEnabled = false;
  if (background && background.complete) {
    ctx.drawImage(background, 0, 0, background.naturalWidth * zoom, background.naturalHeight * zoom);
  }
  const step = gridStep();
  if (state.grid && step >= 4) {
    grid(ctx, zoom, canvas.width, canvas.height, step, step, '#8884');
  }
  // Screen boundaries: the split of the export, and where the background's screens end.
  ctx.save();
  ctx.strokeStyle = '#f80a';
  ctx.setLineDash([4, 4]);
  for (let x = 256; x < canvas.width; x += 256) {
    ctx.beginPath();
    ctx.moveTo(x * zoom + 0.5, 0);
    ctx.lineTo(x * zoom + 0.5, canvas.height * zoom);
    ctx.stroke();
  }
  ctx.restore();

  asset.entities.forEach((entity, index) => {
    const sprite = spriteOf(entity);
    const box = boxOf(entity);
    if (sprite && sprite.image.complete) {
      ctx.drawImage(sprite.image, box.x * zoom, box.y * zoom, box.width * zoom, box.height * zoom);
    } else {
      ctx.save();
      ctx.fillStyle = colourOf(entity.type) + '88';
      ctx.fillRect(box.x * zoom, box.y * zoom, box.width * zoom, box.height * zoom);
      ctx.fillStyle = '#fff';
      ctx.font = Math.max(9, 4 * zoom) + 'px sans-serif';
      ctx.fillText(entity.type.slice(0, 3), box.x * zoom + 2, box.y * zoom + Math.max(9, 4 * zoom));
      ctx.restore();
    }
    if (index === state.selected) {
      outline(ctx, zoom, box.x, box.y, box.width, box.height, accent());
    }
    // The position the export writes: a small cross.
    ctx.save();
    ctx.strokeStyle = index === state.selected ? accent() : '#fff8';
    ctx.beginPath();
    ctx.moveTo(entity.x * zoom - 3, entity.y * zoom + 0.5);
    ctx.lineTo(entity.x * zoom + 4, entity.y * zoom + 0.5);
    ctx.moveTo(entity.x * zoom + 0.5, entity.y * zoom - 3);
    ctx.lineTo(entity.x * zoom + 0.5, entity.y * zoom + 4);
    ctx.stroke();
    ctx.restore();
  });
}

function colourOf(name: string): string {
  let hash = 0;
  for (const c of name) hash = (hash * 31 + c.charCodeAt(0)) >>> 0;
  return ['#e33', '#3a3', '#36e', '#d90', '#a3c', '#0aa', '#c63', '#69c'][hash % 8];
}

function renderCanvas(): void {
  if (!canvas || !asset) return;
  const picture = pictureSize();
  if (picture.width !== canvas.width || picture.height !== canvas.height) {
    canvas.resize(picture.width, picture.height);
  }
  canvas.present();
}

function renderAll(): void {
  renderCanvas();
  renderSide();
  renderSize();
}

function renderSize(): void {
  sizeLine.textContent = '';
  if (size.size) {
    const s = size.size;
    sizeLine.append(
      el('span', { text: s.entities + ' entities' }),
      el('span', { text: s.bytes + ' bytes in ROM' }),
      el('span', { text: s.unpacked + ' with one byte per column' }),
      el('span', { text: s.layout }));
  } else if (size.error) {
    sizeLine.append(el('span', { className: 'warn', text: size.error }));
  }
}

// ---------------------------------------------------------------- canvas input

function hit(p: { x: number; y: number }): number {
  if (!asset) return -1;
  for (let i = asset.entities.length - 1; i >= 0; i--) {
    const box = boxOf(asset.entities[i]);
    if (p.x >= box.x && p.y >= box.y && p.x < box.x + box.width && p.y < box.y + box.height) return i;
  }
  return -1;
}

function onDown(p: { x: number; y: number }, event: PointerEvent): void {
  if (!asset) return;
  if (state.tool === 'place' && event.button === 0) {
    const type = asset.types[state.type];
    if (!type) {
      status.show('Add a type first.', 'error');
      return;
    }
    const index = asset.entities.length;
    edit('Place ' + type.name, a => { a.entities.push({ type: type.name, x: snap(p.x), y: snap(p.y) }); });
    state.selected = index;
    save();
    renderAll();
    return;
  }
  const index = hit(p);
  state.selected = index;
  save();
  if (index >= 0) {
    const entity = asset.entities[index];
    drag = { index, dx: p.x - entity.x, dy: p.y - entity.y, moved: false };
  }
  renderAll();
}

function onDrag(p: { x: number; y: number }): void {
  if (!drag || !asset) return;
  const entity = asset.entities[drag.index];
  const x = snap(p.x - drag.dx), y = snap(p.y - drag.dy);
  if (x !== entity.x || y !== entity.y) {
    entity.x = x;
    entity.y = y;
    drag.moved = true;
    renderCanvas();
    status.hover(entity.type + ' at ' + x + ', ' + y);
  }
}

function onUp(): void {
  if (drag && drag.moved && asset) {
    const moved = asset.entities[drag.index];
    edit('Move ' + moved.type, a => { a.entities[drag!.index] = { ...a.entities[drag!.index], x: moved.x, y: moved.y }; });
  }
  drag = undefined;
}

function onHover(p: { x: number; y: number } | undefined): void {
  if (!p || drag) return;
  const index = hit(p);
  const entity = index >= 0 ? asset?.entities[index] : undefined;
  status.hover(entity ? '#' + index + ' ' + entity.type + ' at ' + entity.x + ', ' + entity.y : p.x + ', ' + p.y + ' → ' + snap(p.x) + ', ' + snap(p.y));
}

function onKey(event: KeyboardEvent): void {
  if (typing(event) || !asset) return;
  const selected = state.selected;
  const entity = asset.entities[selected];
  if ((event.key === 'Delete' || event.key === 'Backspace') && entity) {
    edit('Delete ' + entity.type, a => { a.entities.splice(selected, 1); });
    state.selected = -1;
  } else if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'd' && entity) {
    event.preventDefault();
    duplicate();
  } else if (event.key.startsWith('Arrow') && entity) {
    event.preventDefault();
    const step = gridStep() * (event.shiftKey ? 4 : 1);
    const dx = event.key === 'ArrowLeft' ? -step : event.key === 'ArrowRight' ? step : 0;
    const dy = event.key === 'ArrowUp' ? -step : event.key === 'ArrowDown' ? step : 0;
    edit('Move ' + entity.type, a => {
      a.entities[selected].x = Math.max(0, entity.x + dx);
      a.entities[selected].y = Math.max(0, entity.y + dy);
    });
  } else if (event.key === 'p' || event.key === 'P') {
    setTool('place');
  } else if (event.key === 's' || event.key === 'S' || event.key === 'Escape') {
    setTool('select');
  } else {
    return;
  }
  save();
  renderAll();
}

function setTool(tool: Tool): void {
  state.tool = tool;
  tools.set(tool);
  save();
}

function duplicate(): void {
  if (!asset) return;
  const entity = asset.entities[state.selected];
  if (!entity) return;
  const step = gridStep() < 8 ? 8 : gridStep();
  const index = asset.entities.length;
  edit('Duplicate ' + entity.type, a => { a.entities.push({ ...JSON.parse(JSON.stringify(entity)), x: entity.x + step, y: entity.y }); });
  state.selected = index;
  save();
  renderAll();
}

// ---------------------------------------------------------------- side panel

function prop(parent: HTMLElement, label: string, input: HTMLElement, extra?: HTMLElement): void {
  parent.append(el('span', { text: label }), input, extra ?? el('span'));
}

function numberInput(value: number | undefined, min: number, max: number, onCommit: (value: number) => void, title = ''): HTMLInputElement {
  const input = el('input', { type: 'number', min, max, value: value === undefined ? '' : String(value), title });
  input.addEventListener('change', () => {
    const n = Number(input.value);
    if (input.value !== '' && Number.isFinite(n)) onCommit(clamp(Math.round(n), min, max));
  });
  return input;
}

function fileRow(parent: HTMLElement, label: string, field: 'background' | 'sprites', value: string | undefined): void {
  const input = textInput(value ?? '', field === 'background' ? 'none' : 'boxes', v => edit('Change ' + field, a => {
    if (v) a[field] = v;
    else delete a[field];
  }));
  prop(parent, label, input, el('span', { className: 'group' },
    button('…', 'Choose the file', () => post({ type: 'chooseFile', field })),
    button('Open', 'Open it in its editor', () => { if (value) post({ type: 'openFile', path: value }); })));
}

/** The input of one field value: a choice for named values, a text otherwise; empty means inherited. */
function valueInput(field: EntityField, value: EntityValueText | undefined, inherited: string, onCommit: (value: EntityValueText | undefined) => void): HTMLElement {
  if (field.values && field.values.length > 0) {
    const options: Array<{ value: string; label: string }> = [{ value: '', label: '(' + inherited + ')' }];
    for (const v of field.values) options.push({ value: v.name, label: v.name + (v.value !== undefined ? ' = ' + v.value : '') });
    const current = value === undefined ? '' : String(value);
    if (current && !options.some(o => o.value === current)) options.push({ value: current, label: current });
    return selectBox(options, current, v => onCommit(v === '' ? undefined : parseValue(v)));
  }
  return textInput(value === undefined ? '' : String(value), inherited, v => onCommit(parseValue(v)));
}

function inheritedOf(field: EntityField, type: EntityType | undefined): string {
  const fromType = type?.defaults?.[field.name];
  if (fromType !== undefined) return 'type: ' + fromType;
  return field.default !== undefined ? 'default: ' + field.default : 'default: 0';
}

function renderSide(): void {
  if (!side || !asset) return;
  const a = asset;
  side.textContent = '';

  // The file.
  const file = el('div', { className: 'props' });
  prop(file, 'Name', textInput(a.name ?? '', 'name', v => edit('Rename', x => { x.name = v; })));
  prop(file, 'Prefix', textInput(a.prefix ?? '', 'none', v => edit('Change prefix', x => { x.prefix = v; })));
  fileRow(file, 'Background', 'background', a.background);
  fileRow(file, 'Sprites', 'sprites', a.sprites);
  side.append(el('section', {}, el('h3', { text: 'Entities' }), file));
  if (scene.errors.length > 0) {
    side.append(el('div', { className: 'hint warn', text: scene.errors.join(' · ') }));
  }

  // The selected entity.
  const entity = a.entities[state.selected];
  if (entity) {
    const index = state.selected;
    const type = a.types.find(t => t.name === entity.type);
    const props = el('div', { className: 'props' });
    prop(props, 'Type', selectBox(a.types.map(t => ({ value: t.name, label: t.name })), entity.type,
      v => edit('Change type', x => { x.entities[index].type = v; })));
    prop(props, 'X', numberInput(entity.x, 0, 65535, v => edit('Move', x => { x.entities[index].x = v; })));
    prop(props, 'Y', numberInput(entity.y, 0, 65535, v => edit('Move', x => { x.entities[index].y = v; })));
    for (const field of a.fields) {
      prop(props, field.name, valueInput(field, entity.values?.[field.name], inheritedOf(field, type), v => edit('Set ' + field.name, x => {
        const values = x.entities[index].values ?? {};
        if (v === undefined) delete values[field.name];
        else values[field.name] = v;
        if (Object.keys(values).length > 0) x.entities[index].values = values;
        else delete x.entities[index].values;
      })));
    }
    side.append(el('section', {},
      el('div', { className: 'row spread' }, el('h3', { text: 'Entity #' + index }),
        el('span', { className: 'group' },
          button('Duplicate', 'Copy it next to itself (Ctrl+D)', duplicate),
          button('Delete', 'Delete it (Del)', () => {
            edit('Delete ' + entity.type, x => { x.entities.splice(index, 1); });
            state.selected = -1;
            save();
            renderAll();
          }))),
      props));
  }

  // Types.
  const types = el('div', { className: 'list' });
  a.types.forEach((t, i) => {
    const item = el('button', { type: 'button', className: 'list-item' + (i === state.type ? ' selected' : '') },
      el('span', { className: 'name', text: t.name }),
      el('span', { className: 'count', text: String(a.entities.filter(e => e.type === t.name).length) }));
    item.addEventListener('click', () => { state.type = i; save(); refreshTypeSelect(); renderSide(); });
    types.append(item);
  });
  const typeSection = el('section', {},
    el('div', { className: 'row spread' }, el('h3', { text: 'Types' }),
      el('span', { className: 'group' },
        button('Add', 'Add a type', () => {
          let n = a.types.length + 1;
          while (a.types.some(t => t.name === 'type' + n)) n++;
          edit('Add a type', x => { x.types.push({ name: 'type' + n }); });
          state.type = a.types.length;
          save();
          refreshTypeSelect();
          renderSide();
        }),
        button('Delete', 'Delete the selected type (only when no entity uses it)', () => {
          const t = a.types[state.type];
          if (!t) return;
          if (a.entities.some(e => e.type === t.name)) {
            status.show('Type ' + t.name + ' is used by entities.', 'error');
            return;
          }
          edit('Delete type ' + t.name, x => { x.types.splice(state.type, 1); });
          state.type = 0;
          save();
          refreshTypeSelect();
          renderSide();
        }))),
    types);
  const t = a.types[state.type];
  if (t) {
    const i = state.type;
    const props = el('div', { className: 'props' });
    prop(props, 'Name', textInput(t.name, 'name', v => edit('Rename type', x => {
      const old = x.types[i].name;
      x.types[i].name = v;
      for (const e of x.entities) if (e.type === old) e.type = v;
    })));
    prop(props, 'Id', textInput(t.id === undefined ? '' : String(t.id), 'index ' + i, v => edit('Change type id', x => {
      const value = parseValue(v);
      if (value === undefined) delete x.types[i].id;
      else x.types[i].id = value;
    })), el('span', { className: 'hint', text: 'number or symbol' }));
    const sprites = [{ value: '', label: '(box)' }, ...scene.metasprites.map(m => ({ value: m, label: m }))];
    if (t.metasprite && !scene.metasprites.includes(t.metasprite)) sprites.push({ value: t.metasprite, label: t.metasprite + ' (missing)' });
    prop(props, 'Sprite', selectBox(sprites, t.metasprite ?? '', v => edit('Change sprite', x => {
      if (v) x.types[i].metasprite = v;
      else delete x.types[i].metasprite;
    })));
    for (const field of a.fields) {
      prop(props, field.name, valueInput(field, t.defaults?.[field.name], field.default !== undefined ? 'default: ' + field.default : 'default: 0', v => edit('Set ' + field.name + ' of ' + t.name, x => {
        const defaults = x.types[i].defaults ?? {};
        if (v === undefined) delete defaults[field.name];
        else defaults[field.name] = v;
        if (Object.keys(defaults).length > 0) x.types[i].defaults = defaults;
        else delete x.types[i].defaults;
      })));
    }
    typeSection.append(props);
  }
  side.append(typeSection);

  // Fields.
  const fields = el('div', { className: 'props' });
  a.fields.forEach((field, i) => {
    const values = (field.values ?? []).map(v => v.value === undefined ? v.name : v.name + '=' + v.value).join(', ');
    const row = el('span', { className: 'group' },
      numberInput(field.bits, 1, 16, v => edit('Change bits of ' + field.name, x => { x.fields[i].bits = v; }), 'Width in bits'),
      textInput(values, 'values: a, b=SYMBOL, c=3', v => edit('Change values of ' + field.name, x => {
        const parsed = list(v).map(item => {
          const [name, value] = item.split('=').map(s => s.trim());
          const parsedValue = value === undefined ? undefined : parseValue(value);
          return parsedValue === undefined ? { name } : { name, value: parsedValue };
        });
        if (parsed.length > 0) x.fields[i].values = parsed;
        else delete x.fields[i].values;
      })),
      textInput(field.default === undefined ? '' : String(field.default), 'default 0', v => edit('Change default of ' + field.name, x => {
        const value = parseValue(v);
        if (value === undefined) delete x.fields[i].default;
        else x.fields[i].default = value;
      })),
      button('×', 'Delete the field', () => edit('Delete field ' + field.name, x => {
        x.fields.splice(i, 1);
        for (const e of x.entities) if (e.values) delete e.values[field.name];
        for (const ty of x.types) if (ty.defaults) delete ty.defaults[field.name];
        x.export.layout = x.export.layout.filter(c => c !== field.name);
      })));
    prop(fields, '', textInput(field.name, 'name', v => edit('Rename field', x => {
      const old = x.fields[i].name;
      x.fields[i].name = v;
      for (const e of x.entities) if (e.values && old in e.values) { e.values[v] = e.values[old]; delete e.values[old]; }
      for (const ty of x.types) if (ty.defaults && old in ty.defaults) { ty.defaults[v] = ty.defaults[old]; delete ty.defaults[old]; }
      x.export.layout = x.export.layout.map(c => c === old ? v : c);
    })), row);
  });
  side.append(el('section', {},
    el('div', { className: 'row spread' }, el('h3', { text: 'Fields' }),
      button('Add', 'Add a field every entity has (added at the end of the layout)', () => {
        let n = a.fields.length + 1;
        while (a.fields.some(f => f.name === 'field' + n)) n++;
        edit('Add a field', x => {
          x.fields.push({ name: 'field' + n, bits: 8 });
          x.export.layout.push('field' + n);
        });
      })),
    el('div', { className: 'hint', text: 'Name · bits · named values (name or name=value, a value is a number or a symbol) · default' }),
    fields));

  side.append(exportSection(a.export));
}

function exportSection(x: EntityExport): HTMLElement {
  const props = el('div', { className: 'props' });
  const set = (label: string, change: (e: EntityExport) => void) => edit(label, a => change(a.export));
  const listInput = (value: string[] | undefined, placeholder: string, change: (e: EntityExport, v: string[] | undefined) => void) =>
    textInput((value ?? []).join(', '), placeholder, v => set('Change export', e => change(e, list(v).length > 0 ? list(v) : undefined)));

  prop(props, 'Table', textInput(x.table ?? '', 'name_entities', v => set('Change table', e => { if (v) e.table = v; else delete e.table; })));
  prop(props, 'Layout', listInput(x.layout, 'type, x, y', (e, v) => { e.layout = v ?? ['type', 'x', 'y']; }),
    el('span', { className: 'hint', text: 'type, x, y, template, fields' }));
  prop(props, 'Header', listInput(x.header, 'none', (e, v) => { if (v) e.header = v; else delete e.header; }), el('span', { className: 'hint', text: 'count, groups' }));
  prop(props, 'Group by', listInput(x.groupBy, 'none', (e, v) => { if (v) e.groupBy = v; else delete e.groupBy; }));
  prop(props, 'Group header', listInput(x.groupHeader, 'count + group by', (e, v) => { if (v) e.groupHeader = v; else delete e.groupHeader; }));
  prop(props, 'Grid', selectBox([1, 2, 4, 8, 16, 32].map(g => ({ value: g, label: g + ' px' })), x.grid ?? 1, v => set('Change grid', e => { e.grid = v; })));
  prop(props, 'Bits', el('span', { className: 'group' },
    'type', numberInput(x.typeBits, 1, 16, v => set('Change type bits', e => { e.typeBits = v; })),
    'x', numberInput(x.xBits, 1, 16, v => set('Change x bits', e => { e.xBits = v; })),
    'y', numberInput(x.yBits, 1, 16, v => set('Change y bits', e => { e.yBits = v; }))));
  prop(props, 'Order', selectBox([{ value: 'none', label: 'as placed' }, { value: 'x', label: 'by x' }, { value: 'y', label: 'by y' }], x.order ?? 'none',
    v => set('Change order', e => { e.order = v as EntityExport['order']; })));
  prop(props, 'Positions', selectBox([{ value: 'absolute', label: 'absolute' }, { value: 'delta', label: 'gap from previous' }], x.position ?? 'absolute',
    v => set('Change positions', e => { e.position = v as EntityExport['position']; })));
  prop(props, 'Split', selectBox([{ value: 'none', label: 'one list' }, { value: 'screen', label: 'per screen' }], x.split ?? 'none',
    v => set('Change split', e => { e.split = v as EntityExport['split']; })));
  prop(props, 'End byte', textInput(x.terminator === undefined ? '' : String(x.terminator), 'none', v => set('Change end byte', e => {
    const value = parseValue(v);
    if (typeof value === 'number') e.terminator = value;
    else delete e.terminator;
  })));
  prop(props, 'Pointers', el('span', { className: 'group' },
    textInput(x.pointerTable ?? '', 'no table', v => set('Change pointer table', e => { if (v) e.pointerTable = v; else delete e.pointerTable; })),
    numberInput(x.pointerIndex ?? 0, 0, 255, v => set('Change pointer index', e => { e.pointerIndex = v; }), 'Position in the pointer table')));
  props.append(el('span'),
    el('span', { className: 'group' },
      checkbox('Templates', 'Write each combination of the non-position columns once, and an index per entity', !!x.templates, on => set('Change templates', e => { e.templates = on; })),
      checkbox('Constants', 'Write type ids, value numbers and column positions as constants', x.emitConstants !== false, on => set('Change constants', e => { e.emitConstants = on; }))),
    el('span'));
  return el('section', {}, el('h3', { text: 'Export' }), props, sizeLine);
}

function refreshTypeSelect(): void {
  if (!typeSelect || !asset) return;
  typeSelect.textContent = '';
  asset.types.forEach((t, i) => typeSelect.append(el('option', { value: String(i), text: t.name })));
  typeSelect.value = String(clamp(state.type, 0, Math.max(0, asset.types.length - 1)));
}

// ---------------------------------------------------------------- page

function build(): void {
  app.textContent = '';
  tools = new Choice<Tool>([
    { value: 'select', label: 'Select', title: 'Select and drag entities; arrows move by the grid, Del deletes (S)' },
    { value: 'place', label: 'Place', title: 'Click to place an entity of the chosen type (P)' }
  ], state.tool, tool => { state.tool = tool; save(); });
  typeSelect = el('select', { title: 'Type to place' });
  typeSelect.addEventListener('change', () => {
    state.type = Number(typeSelect.value);
    setTool('place');
    renderSide();
  });
  const zoom = selectBox([1, 2, 3, 4].map(z => ({ value: z, label: z + '×' })), state.zoom, z => {
    state.zoom = z;
    canvas.setZoom(z);
    save();
    renderCanvas();
  }, 'Zoom');
  const toolbar = el('div', { className: 'toolbar' },
    tools.element, el('label', {}, 'Type', typeSelect), separator(),
    el('label', {}, 'Zoom', zoom),
    checkbox('Grid', 'The export grid', state.grid, on => { state.grid = on; save(); renderCanvas(); }),
    separator(),
    button('Open as Text', 'Open the file in a text editor', () => post({ type: 'openAsText' })),
    separator(),
    live.element);

  canvas = new ZoomCanvas(256, 240, drawOverlay);
  canvas.setZoom(state.zoom);
  canvas.frame.classList.add('checker');
  onPointer(canvas, { down: onDown, drag: onDrag, up: onUp, hover: onHover });
  side = el('div', { className: 'side right map-side' });
  const body = el('div', { className: 'body' }, el('div', { className: 'main' }, canvas.frame), side);
  app.append(toolbar, banner.element, body, status.element);
  document.addEventListener('keydown', onKey);
}

function loadImage(info: SceneImage | undefined): HTMLImageElement | undefined {
  if (!info) return undefined;
  const image = new Image();
  image.onload = () => renderCanvas();
  image.src = 'data:image/png;base64,' + info.png;
  return image;
}

start((message: HostMessage) => {
  switch (message.type) {
    case 'init':
      system = message.system;
      build();
      if (message.systemNote) status.show(message.systemNote, 'error');
      break;
    case 'asset': {
      if (message.error || !message.asset) {
        banner.show(message.error ?? 'No asset.', 'error', { label: 'Open as Text', run: () => post({ type: 'openAsText' }) });
        return;
      }
      banner.hide();
      const next = message.asset as EntityAsset;
      next.fields = Array.isArray(next.fields) ? next.fields : [];
      next.types = Array.isArray(next.types) ? next.types : [];
      next.entities = Array.isArray(next.entities) ? next.entities : [];
      next.export = next.export ?? { layout: ['type', 'x', 'y'], grid: 1, typeBits: 8, xBits: 8, yBits: 8, order: 'none', position: 'absolute', templates: false, split: 'none', emitConstants: true, pointerIndex: 0 };
      next.export.layout = Array.isArray(next.export.layout) ? next.export.layout : ['type', 'x', 'y'];
      asset = next;
      if (state.selected >= asset.entities.length) state.selected = -1;
      refreshTypeSelect();
      renderAll();
      status.info(system ? system.id.toUpperCase() : '');
      break;
    }
    case 'scene':
      scene = message.scene;
      background = loadImage(scene.background);
      images.clear();
      for (const [name, info] of Object.entries(scene.sprites)) {
        const image = loadImage(info);
        if (image) images.set(name, image);
      }
      renderAll();
      break;
    case 'size':
      size = { size: message.size, error: message.error };
      renderSize();
      break;
    case 'notice':
      status.show(message.text, message.level);
      break;
    case 'live':
      live.update(message.state);
      break;
  }
});
