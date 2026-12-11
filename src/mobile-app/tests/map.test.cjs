const {test} = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const path = require('node:path');

// Exercise the actual embedded map bridge with Leaflet drawing replaced by in-memory layers.
function loadMap() {
  const layers = new Set(), fits = [], nodes = new Map();
  const map = {
    setView(point, zoom) { fits.push({point, zoom}); return this; },
    fitBounds(points, options) { fits.push({points, options}); return this; },
    invalidateSize() {}, removeLayer(layer) { layers.delete(layer); }
  };
  function layer(kind, point, options = {}) {
    return {
      kind, point, options, addTo() { layers.add(this); return this; },
      setLatLng(p) { this.point = p; return this; }, getLatLng() { return this.point; },
      setStyle(s) { Object.assign(this.options, s); return this; },
      setIcon(icon) { this.options.icon = icon; return this; },
      setRadius(radius) { this.radius = radius; return this; },
      bindTooltip(text) { this.tooltip = text; return this; }
    };
  }
  const L = {
    map: () => map,
    tileLayer: () => ({addTo() { return this; }, on() { return this; }}),
    marker: (p, o) => layer('sensor', p, o),
    circleMarker: (p, o) => layer('phone', p, o),
    circle: (p, o) => layer('accuracy', p, o),
    divIcon: o => o, latLngBounds: p => p
  };
  const window = {};
  const document = {getElementById(id) { if (!nodes.has(id)) nodes.set(id, {style: {}}); return nodes.get(id); }};
  const html = fs.readFileSync(path.join(__dirname, '../SensorApp/Resources/Raw/map.html'), 'utf8');
  const scripts = [...html.matchAll(/<script>([\s\S]*?)<\/script>/g)];
  vm.runInNewContext(scripts.at(-1)[1], {L, window, document, ResizeObserver: class {observe() {}}});
  fits.length = 0;
  return {window, layers, fits, nodes};
}
const sensor = {latitude:47, longitude:26};
const phone = {latitude:47.001, longitude:26.002, accuracy:12};

test('fits two distinct markers once, preserves panning, and recenters both on request', () => {
  const m = loadMap();
  m.window.updateGps(sensor, true, phone, true);
  assert.deepEqual([...m.layers].map(l => l.kind), ['sensor','phone','accuracy']);
  assert.equal(m.fits.length, 1);
  assert.equal(m.fits[0].points.length, 2);
  assert.equal([...m.layers].find(l => l.kind === 'accuracy').radius, 12);
  assert.equal(m.nodes.get('state').style.display, 'none');
  m.window.updateGps({...sensor, latitude:47.01}, true, phone, true);
  assert.equal(m.fits.length, 1);
  m.window.recenterGps();
  assert.equal(m.fits.length, 2);
  assert.equal(m.fits[1].points[0][0], 47.01);
});

test('keeps stale markers distinct and removes stale accuracy and disabled phone', () => {
  const m = loadMap();
  m.window.updateGps(sensor, true, phone, true);
  m.window.updateGps(sensor, false, phone, false);
  assert.equal(m.layers.size, 2);
  assert.match([...m.layers].find(l => l.kind === 'sensor').options.icon.html, /stale/);
  assert.equal([...m.layers].find(l => l.kind === 'phone').options.fillOpacity, .45);
  m.window.updateGps(sensor, true, null, false);
  assert.equal(m.layers.size, 1);
  m.window.updateGps(null, false, null, false);
  assert.equal(m.layers.size, 0);
  assert.equal(m.nodes.get('state').style.display, 'block');
});

test('accepts zero coordinates and rejects invalid points without fitting them', () => {
  const m = loadMap();
  m.window.updateGps({latitude:NaN,longitude:26}, true, {latitude:91,longitude:0}, true);
  assert.equal(m.layers.size, 0);
  assert.equal(m.fits.length, 0);
  m.window.updateGps({latitude:0,longitude:0}, true, null, false);
  assert.equal(m.layers.size, 1);
  assert.equal(m.fits[0].zoom, 16);
});
