// IntuiMetra's own wording in the page's language (M77, design note §4.8). The English is the key:
//   imT('Sign in')   imT`Signed in as ${name}`   (looks up "Signed in as {0}")
// _Words.cshtml loads the language's words before this; in English there are none, and the text comes back as it is.
// A site can edit its translations: escape the result wherever it goes into HTML.
(function () {
    const words = window.imWords || {};
    window.imT = (text, ...values) => {
        const key = typeof text === 'string' ? text : text.reduce((all, part, i) => `${all}{${i - 1}}${part}`);
        const plain = key.replace(/\s+/g, ' ').trim();
        return (Object.hasOwn(words, plain) ? words[plain] : key).replace(/\{(\d+)\}/g, (hole, i) => i < values.length ? String(values[i]) : hole);
    };
    // One English word, two meanings: imTIn('email', 'To') looks up "To [email]".
    window.imTIn = (where, text) => Object.hasOwn(words, `${text} [${where}]`) ? words[`${text} [${where}]`] : text;
    // How dates and numbers are written: as the browser does, or if it's in another language than the page, as the
    // page's language does in the browser's country (US Spanish writes $1,234.50). In an English page it's always the browser's. Checked first: a code the browser refuses would stop dashboards drawing.
    const page = document.documentElement.lang || 'en', own = navigator.language;
    const country = /-([A-Z]{2})\b/.exec(own || '')?.[1];
    window.imLocale = page.startsWith('en') || own?.split('-')[0] === page.split('-')[0] ? own : country && !page.includes('-') ? `${page}-${country}` : page;
    try { new Intl.NumberFormat(window.imLocale); } catch { window.imLocale = undefined; }
})();
