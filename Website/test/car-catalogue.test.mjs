import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createHash } from 'node:crypto';
import { carCard, additionalPages } from '../tools/pages.mjs';

const cars = JSON.parse(readFileSync(new URL('../data/cars.json', import.meta.url)));
const radio = JSON.parse(readFileSync(new URL('../data/radio.json', import.meta.url)));

test('published car downloads match exact bundled packs and exclude the private truck', () => {
  assert.deepEqual(cars.map(c => c.id).sort(), ['formula-3', 'hekla', 'vw-splittie']);
  for (const car of cars) {
    const bytes = readFileSync(new URL('../../Unity/Assets/StreamingAssets/VehiclePacks/' + car.filename, import.meta.url));
    assert.equal(bytes.length, car.bytes);
    assert.equal(createHash('sha256').update(bytes).digest('hex'), car.sha256);
    assert.match(car.url, /^https:\/\/github.com\/wiffair\/earth-unscripted\/releases\/download\//);
  }
});

test('F3 free download retains the paid garage price and current-game requirement', () => {
  const car = cars.find(c => c.id === 'formula-3');
  const page = additionalPages(cars, radio).find(p => p.path === '/cars/formula-3');
  assert.equal(car.credits, 185000);
  assert.match(carCard(car), /185,000 in-game credits/);
  assert.match(page.body, /buy the car in the garage for 185,000 credits/);
  assert.match(page.body, /0\.24\.1-beta\.34 or later required/);
  assert.doesNotMatch(page.body, /This pack costs 0 credits|camper and its cockpit/);
});
