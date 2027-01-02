// Fixed local entry point for WU6P/VOA. Inputs are JSON, never executable text.
import { runDeck } from './engine/voacap.js';
import { p2pDeck, hourCollector } from './web/decks.js';

export function calculate(data, settings) {
    const p = JSON.parse(settings);
    const hours = 'TIME      ' + [p.first, p.last, 1, 1].map(n => String(n).padStart(5)).join('');
    const deck = p2pDeck(p).replace(/^TIME .*$/m, hours);
    const h = hourCollector();
    const result = runDeck(deck, {data, onHour:h.onHour});
    if (result.crashed || !h.rows.length) throw Error('Prediction unavailable');
    return JSON.stringify(h.rows.map(row => ({
        hour: row.hour % 24, muf: row.muf,
        cells: row.f.map(c => ({rel:c.rel, snr:c.snr}))
    })));
}
