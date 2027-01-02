// Copies the dashboard's client files from node_modules into wwwroot/lib (served as /lib).
const fs = require('fs'), path = require('path');
const nm = path.join(__dirname, 'node_modules'), out = path.join(__dirname, 'wwwroot', 'lib');
const copy = (from, to) => fs.cpSync(path.join(nm, from), path.join(out, to), { recursive: true });
fs.rmSync(out, { recursive: true, force: true });
copy('jquery/dist/jquery.min.js', 'jquery.min.js');
copy('knockout/build/output/knockout-latest.js', 'knockout.js');
copy('ace-builds/src-min-noconflict', 'ace');
copy('ace-builds/css', 'ace-css');
copy('devextreme-dist/js/dx.all.js', 'dx.all.js');
copy('devextreme-dist/js/localization', 'dx-messages');               // its own words, by language (M77)
copy('devextreme-dist/css', 'devextreme');                       // dx.light.css + fonts + icons
copy('@devexpress/analytics-core/dist', 'analytics-core');
copy('devexpress-dashboard/dist', 'dashboard');
copy('exceljs/dist/exceljs.min.js', 'exceljs.min.js');          // Explore's Excel export (M48)
copy('file-saver/dist/FileSaver.min.js', 'FileSaver.min.js');
console.log('Copied dashboard client files to wwwroot/lib');
