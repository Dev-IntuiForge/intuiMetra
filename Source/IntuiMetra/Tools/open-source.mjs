// Writes the list behind About's Open source button: wwwroot/licences/open-source.json. The licence texts beside it
// come from each project itself. Run it after adding or updating a library: node Tools/open-source.mjs
// It stops if a library that ships isn't in the list, or its licence text is missing.
import fs from 'fs';
import path from 'path';
import { fileURLToPath } from 'url';

const root = path.dirname(path.dirname(fileURLToPath(import.meta.url)));
const server = path.join(root, 'IntuiMetra.Server'), out = path.join(server, 'wwwroot', 'licences');
const read = f => JSON.parse(fs.readFileSync(f, 'utf8'));

const nuget = [
    ['MailKit', 'MIT', 'Sends email', 'mailkit.txt'],
    ['MimeKit.Core', 'MIT', 'Builds email messages', 'mimekit.txt'],
    ['SSH.NET', 'MIT', 'Sends files by SFTP', 'sshnet.txt'],
    ['FluentFTP', 'MIT', 'Sends files by FTP and FTPS', 'fluentftp.txt'],
    ['BouncyCastle.Cryptography', 'MIT', 'Encryption for SFTP and email', 'bouncycastle.txt'],
    ['Npgsql', 'PostgreSQL licence', 'Connects to PostgreSQL', 'npgsql.txt'],
    ['Ical.Net', 'MIT', 'Schedules', 'ical.txt'],
    ['NodaTime', 'Apache 2.0', 'Dates and time zones', 'nodatime.txt'],
];
const npm = [
    ['jquery', 'jQuery', 'MIT', 'Used by the dashboards', 'jquery.txt'],
    ['knockout', 'Knockout', 'MIT', 'Used by the dashboards', 'knockout.txt'],
    ['ace-builds', 'Ace', 'BSD 3-Clause', 'The SQL editor', 'ace.txt'],
    ['exceljs', 'ExcelJS', 'MIT', 'Excel files from Explore', 'exceljs.txt'],
    ['file-saver', 'FileSaver.js', 'MIT', 'Saves files from the browser', 'filesaver.txt'],
];
// Shown as one entry, or commercial (DevExpress has its own licence), or Microsoft's own.
const covered = /^(Microsoft\.(Extensions|Win32|AspNetCore|NETCore|Bcl|Data)|System|DevExpress|NETStandard|runtime)\b/i;

const shipped = {};
for (const dir of ['IntuiMetra.Server', 'IntuiMetra.Central', 'IntuiMetra.Automation', 'IntuiMetra.Loader', 'Agents/RP9']) {
    const assets = path.join(root, dir, 'obj', 'project.assets.json');
    if (!fs.existsSync(assets)) throw new Error(`Build ${dir} first.`);
    for (const [id, x] of Object.entries(read(assets).libraries)) if (x.type === 'package') { const [name, version] = id.split('/'); shipped[name] = version; }
}
const own = [['Microsoft.Web.WebView2', 'BSD 3-Clause', 'Shows IntuiMetra Central’s windows', 'webview2.txt'], ...nuget];
// Oracle's driver (the Retail Pro 9 agent) is free to use but not open source: it comes with its own LICENSE.txt.
const notOpen = ['Oracle.ManagedDataAccess.Core'];
const missing = Object.keys(shipped).filter(n => !covered.test(n) && !notOpen.includes(n) && !own.some(x => x[0] === n));
if (missing.length) throw new Error(`Not in the list: ${missing.map(n => `${n} ${shipped[n]}`).join(', ')}`);

const list = [
    ...own.map(([id, licence, use, file]) => {
        if (!shipped[id]) throw new Error(`${id} no longer ships: take it out of the list.`);
        return { name: id === 'MimeKit.Core' ? 'MimeKit' : id === 'Microsoft.Web.WebView2' ? 'WebView2 SDK' : id, version: shipped[id], licence, use, file };
    }),
    ...npm.map(([id, name, licence, use, file]) => ({ name, version: read(path.join(server, 'node_modules', id, 'package.json')).version, licence, use, file })),
    { name: '.NET and ASP.NET Core', licence: 'MIT', use: 'What IntuiMetra is built on', file: 'dotnet.txt' },
].sort((a, b) => a.name.replace(/^\./, '').localeCompare(b.name.replace(/^\./, ''), 'en', { sensitivity: 'base' }));
for (const x of list) if (!(fs.statSync(path.join(out, x.file), { throwIfNoEntry: false })?.size > 300)) throw new Error(`${x.file} is missing.`);
fs.writeFileSync(path.join(out, 'open-source.json'), JSON.stringify(list, null, 2) + '\n');
console.log(`${list.length} libraries: ${list.map(x => `${x.name} ${x.version ?? ''}`.trim()).join(', ')}`);
