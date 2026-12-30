import { writeFileSync } from 'node:fs';

// Train a small neural network on mixed synthetic spectral envelopes.
// Bands represent rumble, footfall, low mids, scuff and upper treble.
let seed = 227245;
const random = () => ((seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0) / 2 ** 32);
const between = (min, max) => min + (max - min) * random();
const logRange = (min, max) => 10 ** between(min, max);
const feature = e => Math.max(-3, Math.min(3, (Math.log10(Math.max(e, 1e-12)) + 5) * .5));
const sigmoid = x => 1 / (1 + Math.exp(-x));
function example() {
  const step = random() < .49, impact = random() < .34;
  const bands = Array.from({ length: 5 }, () => logRange(-10, -6.8));
  if (random() < .65) bands[Math.floor(random() * 5)] += logRange(-7, -3);
  if (step) {
    const level = logRange(-5, -2.8);
    bands[0] += level * logRange(-3.1, -1.4);
    bands[1] += level * between(.35, 1.2);
    bands[2] += level * logRange(-2.4, -.8);
    bands[3] += level * logRange(-1.3, .06);
    bands[4] += level * logRange(-3.2, -1.8);
  }
  if (impact) {
    const level = logRange(-2.2, -.65);
    const bassHeavy = random() < .55;
    bands[0] += level * between(bassHeavy ? .25 : .025, bassHeavy ? 1 : .2);
    bands[1] += level * between(.09, .42);
    bands[2] += level * between(.07, .38);
    bands[3] += level * between(.045, .46);
    bands[4] += level * between(.025, .42);
  }
  const attack = bands.reduce((a, b) => a + b, 0) * between(.7, 2.1);
  return [[...bands.map(feature), feature(attack)], [step ? (impact ? .35 : 1) : 0, +impact]];
}
const hidden = 12;
const first = Array.from({ length: hidden * 7 }, () => between(-.3, .3));
const second = Array.from({ length: 2 * (hidden + 1) }, () => between(-.3, .3));
function forward(x) {
  const h = Array.from({ length: hidden }, (_, j) => {
    const offset = j * 7;
    return Math.tanh(x.reduce((sum, v, i) => sum + v * first[offset + i], first[offset + 6]));
  });
  const y = [0, 1].map(j => {
    const offset = j * (hidden + 1);
    return sigmoid(h.reduce((sum, v, i) => sum + v * second[offset + i], second[offset + hidden]));
  });
  return [h, y];
}
for (let k = 0; k < 72000; k++) {
  const [x, target] = example();
  const [h, y] = forward(x);
  const loss = y.map((v, i) => v - target[i]);
  const rate = .022 * (1 - .75 * k / 72000);
  for (let j = 0; j < hidden; j++) {
    const gradient = (loss[0] * second[j] + loss[1] * second[hidden + 1 + j]) * (1 - h[j] ** 2);
    for (let i = 0; i < 7; i++) first[j * 7 + i] -= rate * gradient * (i === 6 ? 1 : x[i]);
  }
  for (let j = 0; j < 2; j++)
    for (let i = 0; i <= hidden; i++) second[j * (hidden + 1) + i] -= rate * loss[j] * (i === hidden ? 1 : h[i]);
}
const hits = [0, 0];
for (let k = 0; k < 3000; k++) {
  const [x, target] = example();
  const [, y] = forward(x);
  for (let j = 0; j < 2; j++) hits[j] += (y[j] >= .5) === (target[j] >= .5);
}
console.log('Synthetic holdout agreement, step and impact %:', hits.map(n => (n / 30).toFixed(1)).join(', '));
const round = weights => weights.map(x => Number(x.toFixed(6)));
writeFileSync(process.argv[2], JSON.stringify({ Version: 1, First: round(first), Second: round(second) }) + '\n');
