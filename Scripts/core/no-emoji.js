// The app does not accept emoji (owner's request, 2026-12-02): typed or pasted emoji are removed from text fields at
// once, on every page including the guest form. The server strips them too (Coerce.StripEmoji), with the same ranges.
const EMOJI = /[\u{1F000}-\u{1FAFF}\u{2600}-\u{27BF}\u{2B00}-\u{2BFF}\u{FE00}-\u{FE0F}\u{200D}\u{20E3}\u{2122}\u{2139}\u{231A}\u{231B}\u{2328}\u{23CF}\u{23E9}-\u{23FA}\u{E0020}-\u{E007F}]/gu;
const TEXT_FIELDS = 'textarea, input:not([type]), input[type="text"], input[type="search"], input[type="email"], input[type="tel"]';

export const stripEmoji = value => value.replace(EMOJI, '');

export function initNoEmoji() {
  document.addEventListener('input', event => {
    const field = event.target;
    // Leave input-method composition alone (Thai keyboards); the text is checked when it is committed.
    if (event.isComposing || !field.matches?.(TEXT_FIELDS)) return;
    const cleaned = stripEmoji(field.value);
    if (cleaned === field.value) return;
    const caret = field.selectionStart === null ? null : stripEmoji(field.value.slice(0, field.selectionStart)).length;
    field.value = cleaned;
    if (caret !== null && field.type !== 'email') field.setSelectionRange(caret, caret);
  });
}
