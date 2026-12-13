# IntuiMetra and MetraGo — application design note

**Status:** draft for review, 2026-12-13
**Scope:** the IntuiMetra application layer on the `intuiforge` PostgreSQL datastore: designing dashboards, Custom Views, automation, the MetraGo web viewer, security and licensing.
**Companion documents:**
- `RP8Datastore-NET8-Conversion-Analysis.md`: the datastore, agents and decisions D1–D81.
- `Schema/intuiforge_v0_draft.sql` §7: the `metra` schema.
- IntuiPortal `docs/design/alerts.md` §13: licence seats, `<Seats>`/`<LicenceType>` and check-in.

Decisions here are numbered **M1…** so they don't clash with the datastore's D-numbers.
- **Decided** means Jeff has said so.
- **Recommended** means proposed in this note and waiting for review.

---

## 1. Background and the problem being solved

IntuiMetra follows the **principles** of FlexQuery 360: a Windows app for designing DevExpress dashboards, plus a web viewer for using them. It is **built from the ground up**. Jeff keeps the FlexQuery 360 IP, so no FQ360 code is reused. Where FQ360 behaviour matters, it is described in words and built fresh (M1, decided).

FQ360 designed dashboards with the DevExpress **WinForms** dashboard designer and showed them with the **web** dashboard components. Some dashboards designed in WinForms didn't work on the web. The dashboard XML format is shared, but the WinForms designer can save things the web runtime can't resolve or won't run:

| Cause | What happens on the web |
|---|---|
| Inline connection parameters, or connection names that only exist in the WinForms app's config | The web server can't resolve the connection |
| Custom SQL queries | Blocked by default in the web dashboard for security |
| Custom functions, object/EF data sources or event handlers registered only in the WinForms process | Unknown on the server |
| WinForms custom dashboard items | No web counterpart unless a JS item is also written |
| Excel or extract data sources with local file paths | The server can't see the file |
| A different DevExpress version for designer and viewer | Subtle differences in behaviour |

Only the last cause comes from version drift. The rest come from **designing in one runtime and running in another**. The fix is one runtime.

## 2. The products

| Product | Who uses it | What it does |
|---|---|---|
| **IntuiMetra** | Back office: usually one admin user | Windows app. Designs dashboards and Custom Views, sets up automation, and manages MetraGo users, groups and permissions |
| **MetraGo** (working name) | Viewers, from any browser on the company network or VPN | Web app. Shows published and permitted Custom Views. **It can never design** (M9) |
| **Automation engine** | Nobody directly | Runs Custom Views non-interactively on a schedule (§5) |

MetraGo runs **on the datastore server**, beside PostgreSQL and the RIQ LicenceServer (M7, decided). Running the automation engine there too is recommended (M7a), for the reasons in M4.

## 3. Architecture

```
 IntuiMetra (WinForms)                         Browsers (VPN / LAN)
 ┌──────────────────────────┐                  ┌──────────────────┐
 │ Custom View manager,     │                  │ MetraGo viewer   │
 │ automation, users        │                  │ (viewer only)    │
 │ ┌──────────────────────┐ │                  └────────┬─────────┘
 │ │ WebView2: DevExpress │ │                           │ https
 │ │ web dashboard        │ │                           │
 │ │ DESIGNER             │ │                           │
 │ └──────────┬───────────┘ │                           │
 └────────────┼─────────────┘                           │
              │ https + client certificate              │
 ┌────────────▼─────────────────────────────────────────▼─────────┐
 │ Datastore server                                               │
 │  Designer endpoint ──┐                 ┌── MetraGo endpoint    │
 │                      ▼                 ▼                       │
 │        Shared dashboard backend (one library)                  │
 │        storage · connection provider · functions · policy      │
 │                      │                                         │
 │        Automation engine ── inputs ── outputs                  │
 │                      │                                         │
 │        PostgreSQL `intuiforge`        RIQ LicenceServer        │
 └────────────────────────────────────────────────────────────────┘
```

- **M2 (recommended): design with the web designer only.** IntuiMetra hosts the DevExpress **web** dashboard designer in a WebView2 control. A dashboard that saves is therefore already valid for the web, so the WinForms dashboard designer is not used.
- **M3 (recommended): one shared dashboard backend.** A single library holds the dashboard configurator, the Custom View storage, the connection provider, any custom functions, and the data-source policy (§4.3). The designer endpoint, the MetraGo endpoint and the automation engine all use it, so they behave the same way.
- **M4 (recommended): IntuiMetra's designer uses the server's backend.** The PCs running IntuiMetra hold **no database credentials**, and design, viewing and automation all work on the same data with the same licence check. A local in-process designer for offline work is possible later if needed.
- **M5 (recommended): web host for MetraGo.** The DevExpress Blazor dashboard component is a thin wrapper around the same JavaScript dashboard control and ASP.NET Core backend. Choose the host that makes JS extensions easy: ASP.NET Core with the JS control directly, or Blazor with JS interop. Custom dashboard items are written once, as web items.

## 4. Data

### 4.1 One database, one connection

- **M6 (decided):** PostgreSQL is the schema everything is pre-processed into, so dashboards use **one connection**.
- **M6a (recommended):** the connection is named `IntuiMetra` and resolved by the shared backend's connection provider. The validator (§4.4) rejects any other name, and no dashboard ever stores connection parameters.
- **The dashboard login role** is a member of `intui_reader` (roles script) and can only read the reporting views. That limits what a dashboard can reach, including SQL written by an AI agent.

### 4.2 Views replace FQ360's SQL macros

FQ360 assembled SQL from macro snippets that allowed for different source databases, and the macros also helped AI. Both jobs are now done better by **PostgreSQL views** (M8, decided):
- There is one schema, so no dialect handling is needed.
- The agents load data already transformed, so view SQL stays simple and fast.
- Views are easy for AI to discover and use.

Recommended view layers:

| Layer | Contents |
|---|---|
| `stage` / source | Raw rows per source, loaded by agents and input connectors |
| `core` | The canonical datastore schema (D-decisions) |
| Reporting views | Named for what they answer (e.g. sales by site and day, on hand). Grain and units are stated. Materialized where queries are heavy |

**Every reporting view and column gets a `COMMENT ON`** describing its meaning, units and grain, so people and AI agents read the semantic layer straight from the catalog.

### 4.3 How data sources are written

- **M10 (decided): three equal ways** to make a dashboard's SQL data source:
  1. SQL typed by hand;
  2. the DevExpress visual query builder;
  3. an AI agent (optional).

  All three produce the same thing: a SQL data source in the dashboard XML, selecting from the reporting views. **Stored source SQL is no longer needed**, because the views take its place.
- **Schema note:** `metra.data_source.sql_text` (D53) stored SQL separately. Under M10, data sources live inside the dashboard XML, so whether `metra.data_source` and `metra.dashboard_data_source` stay is an open item (O-M1).
- **Data-source policy, enforced in the shared backend:**
  - only the `IntuiMetra` connection;
  - queries over reporting views, with custom SQL allowed only where it passes validation;
  - no local file paths;
  - only registered functions;
  - only item types that have a web implementation.

### 4.4 Validation pipeline

Every saved dashboard goes through the same validation, whether a person, the query builder or an agent made it:
1. **Load** the XML through the DevExpress dashboard object model, which catches structural errors.
2. **Check the policy** in §4.3.
3. **Fill** each data source against the database, which catches bad columns, joins and parameters.
4. **Export a headless preview** to PNG or PDF with the non-visual dashboard exporter, for the agent or a reviewer to look at.

Dashboards that fail aren't published. The same validator produces a migration report for existing FlexQuery 360 dashboards: it lists what each needs changed. Those dashboards are rebuilt, not ported, under M1.

### 4.5 AI agents

An agent is **optional** and only one way to write a data source or dashboard (M10). It works through tools:
- list reporting views and columns, with their comments;
- known-good XML templates for each item type;
- validate (§4.4);
- export a preview.

**Agents write the transformations and definitions (views, input mappings, output maps, dashboards) when they're built. The runtime runs them as fixed definitions.** No refresh or automated run depends on an agent being in the loop, which keeps runs repeatable, auditable and free of per-run AI cost. A person reviews generated work in the designer before publishing it.

## 5. Custom Views

### 5.1 The Custom View is the unit (M11, decided)

A **Custom View** is a row in its own table. It holds a dashboard and everything needed to run it automatically. Custom Views keep navigation and ownership manageable:
- **Ownership:** a user group, or **administrators only**.
- **Published** means visible to all users, with no restrictions.

Each Custom View has up to three stages, all optional:

| Stage | Stores | Run interactively | Run automatically |
|---|---|---|---|
| **Input** | Which inputs to refresh first (e.g. Shopify) | Refresh on demand, with "data as at" shown | Refreshed before running |
| **Process** | Dashboard XML (single connection), and/or a source view plus a **map** | User explores | Data filled headless |
| **Output** | Default printer and print setup, export format, mail, or a target such as Prism, RP or Shopify | Defaults offered, user may change them | Defaults applied without prompting |

### 5.2 Automation (M12, decided)

**Automation means running one or more Custom Views automatically instead of interactively**, using the defaults each one stores. For example:
- A Custom View with a default printer and print setup **prints** when it is automated.
- A Custom View that defines an update to Prism stores the **map**. When it's automated, the engine reads the source, applies the map and calls the output stage.

An **automation job** is:
- a schedule;
- an ordered list of Custom Views;
- parameter values for this run;
- the identity it runs as;
- the host it runs on.

Every run writes a run log: start and end, the outcome of each stage, what printed and where, and what was sent where.

### 5.3 Design points (recommended)

- **Printing:** printer names belong to a machine, and Windows services have known problems printing from the background service session. Jobs that print are tied to a named host, and run either as a user account or by printing an exported PDF. Each Custom View stores a fallback printer.
- **Output maps** are data, not code: source column → target field, a transform, and a key match. Each target has an output adapter (Prism, RP8 through the bridge CSV, RP9, Shopify). Updates are **safe to repeat**: an outbox or log table records what was sent, so a rerun sends only changed rows and failures can be retried. That log can itself feed a sync-status dashboard.
- **Versioning:** a Custom View has a draft and a published version. Scheduled runs and MetraGo always use the **published** version.
- **Schema note:** the existing `metra.dashboard` (D53) already has the owner model (public / site / brand / user / group). The Custom View either extends it or replaces it. Ownership by **administrators only** isn't an owner type yet (O-M2).

## 6. Inputs and integration endpoints

### 6.1 Inputs: an in-house CData-like layer (M13, decided)

External systems such as **Shopify are input sources**. Their data is processed into the database so a SQL data source can work with it. CData was considered, but its licensing makes it impractical, so IntuiMetra builds its own.

Recommended pattern:
- A **connector per source type** pulls data **incrementally** into a raw schema for that source, keeping a **high-water mark**: the timestamp or ID it last read up to.
- The raw rows are then normalised into `core`, and reporting views sit on top.
- To dashboards, every source is simply the database.

### 6.2 Integration endpoints: not dashboard data sources

Integrations such as Shopify ↔ RP still need connections to other systems, and those connections are only ever used by the **automation engine**, never by dashboards. Each endpoint is typed:
- type: Oracle, SQL Server, HTTP API, or file/CSV bridge;
- connection details and **encrypted credentials**;
- direction: read, write-back, or both.

Sync between two systems always goes **through the database**:
1. Pull both sides into staging and mapping tables.
2. Reconcile there.
3. Push the changes out through output adapters.

Every exchange is logged and can be re-run.

### 6.3 The connection registry

- **Today:** connections are kept in a VistaDB database.
- **Recommended (M14):** move the registry into PostgreSQL, which is always present. Put it in its own schema (e.g. `integration`) that only the engine's role can read; the dashboard role never sees it.
- **Retire VistaDB** with a one-time import that re-encrypts the secrets.
- **The one exception** is PostgreSQL's own connection, which can't live in PostgreSQL. It stays in a local configuration file on the server.

## 7. Security

### 7.1 Database credentials (M15, recommended)

The datastore's defaults apply: no hardcoded passwords (D15), and Windows SSPI first (D23).

Where a password is needed for the `IntuiMetra` login:
- **Generate it randomly at install.** It is never hardcoded, never shown, and never the licence password itself.
- **Encrypt the stored copy with a key derived from the IntuiMetra licence password.** It can then be recovered on a rebuilt or replacement server from the licence password alone.
  - Machine-bound encryption (DPAPI) can't do this: a Comet backup restored to a different machine can't decrypt it. Comet backups still matter, but recovery doesn't depend on them.
  - If the licence password changes, IntuiMetra re-encrypts the stored copy. The database password doesn't change.
- **A "Reset database credential" action** in IntuiMetra, for administrators only, generates a new password and applies it with `ALTER ROLE`. Credential loss can then never stop a site from working.

### 7.2 MetraGo can never design (M9, decided; enforcement recommended)

Only IntuiMetra designs. This is enforced on the server, in layers:
1. **Viewer-only build.** MetraGo runs the dashboard control in viewer-only mode, and its backend registers no design features: no data source wizard, no connection list, no SQL editing.
2. **Read-only storage.** MetraGo loads only published or permitted Custom Views. Save attempts are refused and logged.
3. **Separate designer endpoint.** It has its own port and accepts only IntuiMetra. The IntuiMetra installer issues a **client certificate**, and IntuiMetra's WebView2 presents it; ordinary browsers can't.
4. **Designer permission and an admin seat.** The signed-in user needs the right access level (`metra.app_user.access_level` ADMIN/DESIGNER) **and** an available `AdminUsers` seat (§8). With `AdminUsers=0`, the designer endpoint refuses everything.

### 7.3 Users, sign-in and HTTPS

- **M16 (decided): IntuiMetra manages users and permissions.** It sets up MetraGo's users, logins, groups and permissions (`metra.app_user`, `metra.user_group`, D54), and MetraGo only reads them.
  - **Sign-in:** Windows sign-in where there's a domain, otherwise IntuiMetra accounts with standard password hashes. The authentication method is datastore open item O34.
- **M17 (decided): MetraGo must use HTTPS.** The IntuiForge certificate used for IntuiPay/Hermes is acceptable (IntuiForge root and IF\SSL; never the legacy RIQ certificates). Two things to check:
  - **Server names:** the certificate must cover every name or IP users type over the VPN (short name, full name, VPN IP).
  - **Trust:** devices must trust the IntuiForge root. Company PCs get it through the installer or Group Policy. Phones and tablets need it installed by hand, or the fallback is a public certificate on a real domain name.
- The VPN is the outer wall; signing in is still needed because Custom Views have owners.

## 8. Licensing

### 8.1 The model (M18, decided)

**There are two licence types (Jeff, 2026-12-13):**
- **Allocated:** each seat is assigned to a specific client. IntuiPay works this way: one seat per lane, so devices match seats.
- **Floating:** the quantity is the most seats in use **at any one time**. For example, 10 users can share a licence with a quantity of 5, but only 5 can use it at once. MetraGo viewers work this way, so devices and named users can outnumber the quantity.

**One subscription represents one licence.**

| What | Where it's held | Priced as |
|---|---|---|
| **MetraGo viewers** | **SOLO Quantity** on the licence (the RIQ LicenceServer already takes its seat limit from `QuantityOrdered`). `<LicenceType>Floating</LicenceType>` | Per viewer, the subscription's main line |
| **IntuiMetra admin users** | Custom Data parameter **`<AdminUsers>`**, default **1** | A separate line item: a **SOLO-less portal licence** on the same subscription. Priced independently, likely higher (more like a site licence), but kept flexible |

- **Seat count:** SOLO Quantity is the number of viewer licences, and the subscription renews on it (Jeff, 2026-12-13).
  - **Tested 2026-12-13:** SOLO Quantity *can* be edited on an existing licence in the SOLO web UI (changed from 1 to 3), and Synchronise with SOLO then updated the portal's quantity.
  - So a viewer-count change today is: staff edit Quantity in SOLO, then run Synchronise with SOLO.
  - **The SOLO API can't change it (checked 2026-12-13 against the SOLO XML License Service manual).** Quantity is an input only to `Add`/`AddS`, which create a new licence. `UpdateActivationFields`, the only method that edits licence fields, covers Status, activations and deactivations, the licence counter, expiry, LicenseUpdate, the serial number text and allowed IPs, but not Quantity. The registration, user-defined-field and Custom Data updates don't touch it, and the Customer service only reads it.
  - **So the process is manual and already works:** edit Quantity in the SOLO web UI, then run Synchronise with SOLO. Changing the viewer count is rare, so this is acceptable. `<Seats>` isn't needed for IntuiMetra.
  - SoftwareKey offers customised web services on request, if this ever needs automating.
- **Devices are not seats.** Viewers are floating, so the portal will normally record **more MetraGo devices than the viewer quantity**: people sign in from different PCs, phones and tablets. That is expected and is never billed or flagged as excess. Compliance for viewers comes from the floating figures (peak concurrent use, seats declined), not from the device count. This matches the portal's licence dashboard, which leaves floating licences out of device allocation (licence-dashboard.md LD29).
- **Floating viewers:** a floating licence is a user allocated a seat for the life of their session. Session tracking is in the RIQ LicenceServer. MetraGo's server:
  - checks out a seat at sign-in;
  - renews it while the user is active;
  - releases it at sign-out or idle timeout;
  - uses one seat per signed-in user, however many tabs or devices they have.

  Floating licences are **supported but untested** in the LicenceServer. MetraGo is their first real use (test plan in §8.5).
- **`AdminUsers=0`** gives a viewer-only install: MetraGo and automation run with no back-office design or admin, for example on a dedicated dashboard server. Admin then happens from an IntuiMetra install elsewhere that shares the same database.
- **IntuiMetra admin seats are floating: simultaneous users (M22, decided).** In principle an IntuiMetra user is an allocated seat, because more than one person can only use it through something like an RDP session. But Citrix can assign a different server to each session depending on load, so the seat can't belong to a machine. `AdminUsers` is therefore the most IntuiMetra users at any one time.

### 8.1a Split installs and Citrix (M23)

**Decided:** MetraGo needs **one fixed server** with its **local RIQ LicenceServer**, and IntuiMetra can run elsewhere, e.g. on Citrix. **Recommended:** the details below.

**Lesson from FlexQuery V5:** an RP9 customer runs FlexQuery V5 on Citrix and at first couldn't get more than one user working, because user sessions were flagged **locally on whichever Citrix server ran the session**. Each server only saw its own sessions. That customer is interested in dashboards, and is the reference case for this layout:

| Where | What runs there |
|---|---|
| **Fixed server** | PostgreSQL, the shared dashboard backend, MetraGo, automation, the RIQ LicenceServer (the licence's one activation for this layout), IFAgent |
| **Citrix servers** (assigned by load) | The IntuiMetra app only |

- **Session tracking is central, never local.** IntuiMetra on any Citrix server checks out its admin seat from the **fixed server's** LicenceServer, the same one that tracks MetraGo viewers. Citrix servers run no LicenceServer and hold no activation, so it doesn't matter which server Citrix picks.
- **The LicenceServer must accept remote connections.** IntuiMetra reaches the fixed server's LicenceServer over the network, using HTTPS with the IntuiForge certificate and the same client certificate as the designer endpoint.
  - **There is precedent:** IntuiPay's HermesServer can already point at another LicenceServer, through the `LicenseServerUrl` server setting that IFMonitor's licence form edits (`Hermes.Monitor/Forms/frmLicense.cs`). It was built expecting this need.
  - **It needs revisiting:** that feature predates the move to offline-first operation, so it must be re-tested end to end to confirm the offline changes haven't broken remote use (Jeff, 2026-12-13).
- **IntuiPay doesn't change (decided).** Offline operation needs a valid **local** LicenceServer, so every IntuiPay PC keeps its own activated LicenceServer. The remote option stays valid for IntuiPay but is now very unlikely to be needed.
- **Allocation is by ClientID (Jeff).** The LicenceServer only needs a **ClientID** to allocate an unallocated seat automatically. This was tested when the LicenceServer was built. So:
  - **Remote IntuiMetra** sends a ClientID to the fixed server's LicenceServer. That's the existing mechanism, not new LicenceServer work.
  - **IntuiMetra: the ClientID is the user name.** Admin users are named people, not a PC or Citrix server, so a user moving between Citrix servers is still the same client and holds one seat.
    - If the device ever matters, Citrix and RDP sessions give the name of the connecting device in the `CLIENTNAME` environment variable.
  - **MetraGo: the ClientID is device + user (decided).** Shared logins are normal: 20 stores may all sign in as `Store` (`metra.app_user` allows site logins, D54). So the user name alone would make 20 stores one client.
  - **How MetraGo knows the device (decided, Jeff 2026-12-13):** a browser doesn't reveal its PC name, and over the VPN the IP address isn't reliable either (NAT, DHCP). So MetraGo issues each browser a **persistent device token**: a long-lived, HTTPS-only cookie created at first sign-in. The token can be given a readable name, e.g. "Albany counter", entered at first use or in IntuiMetra. Then:
    - ClientID = device token + user name, so **one floating seat per user per device** (Jeff, 2026-12-13). Several tabs in the same browser are still one seat;
    - the same person in two browsers takes two seats;
    - a browser whose cookies were cleared becomes a new device, and its old lease simply times out;
    - the tokens are the MetraGo devices the portal tracks (§8.4);
    - the client IP address is **recorded with each device for information** (shown in IntuiMetra and the check-in), but isn't used as the identity: NAT can make a whole store, or a whole VPN, share one address, DHCP can change a device's address, and a terminal server gives every user the same address.
- **Choosing a LicenceServer (decided):** when IntuiMetra or MetraGo finds no local LicenceServer, it **asks which LicenceServer to use** and stores the address, much like IFMonitor's `LicenseServerUrl`. A Citrix server running IntuiMetra points at the fixed server.
- **The installer (decided):** the LicenceServer is its own **package or group in the installer**, so it can be left out. Citrix servers install IntuiMetra without it, and the fixed server installs it.
- **The designer endpoint and its client certificate** are installed per Citrix server, or once in a shared location the Citrix servers all use.
- **Seat identity is the user's session** (user name plus session), not the machine name, so one user moving between Citrix servers doesn't use two seats.
- **IntuiMetra** most likely needs just one user, because it's the back office.

### 8.2 The portal sets `AdminUsers` (M19, decided)

The portal writes `<AdminUsers>` to the subscription's SOLO licence from the admin line item's quantity, and writes 0 when that line is removed. It uses the same Custom Data write it already uses for `<LicenseExpiry>` (and plans to use for `<Seats>` and `<LicenceType>`). This is a small special case in the portal.
- **Failed writes:** if SOLO can't be reached, the subscription is flagged "not yet applied" and retried, so the portal and SOLO never quietly drift apart.
- **Reductions** take effect at the site's next licence refresh. A signed-in admin is never cut off mid-session.

- **Prerequisite (a SOLO action for Jeff):** the portal only *sets* values in Custom Data elements that already exist. It never creates them (alerts.md §13.1). So **`<AdminUsers>1</AdminUsers>` must be added to the IntuiMetra product's default Custom Data in SOLO**, and any existing IntuiMetra licences need the same one-off fill.

### 8.3 "Synchronise with SOLO" treats IntuiMetra licences as a special case (M20)

**Decided:** the sync handles IntuiMetra licences as a special case. **Recommended:** the details below.

The portal's **Company › Licences › Synchronise with SOLO** (IntuiPortal `server/src/services/solo-licence-sync.service.ts`, `utils/solo-licence-sync.ts`) links, creates and updates portal licences from what SOLO holds. Today it takes the portal quantity from SOLO's licence Quantity and reads only `<LicenseExpiry>` and `<IsDealer>` from Custom Data. For IntuiMetra licences it should also:

1. **Viewer quantity from SOLO Quantity.** The sync already does this. Nothing special is needed: an edited Quantity in SOLO updates the portal (tested 2026-12-13).
2. **Admin line from `<AdminUsers>`.** The sync reads `<AdminUsers>` and makes sure the subscription has the SOLO-less **IntuiMetra admin** licence with that quantity:
   - **missing and `AdminUsers` ≥ 1:** create it on the same $0 "SOLO licence sync" order;
   - **present with a different quantity:** show the difference to decide on;
   - **present while `AdminUsers` is 0:** offer to retire it.
3. **Never link the admin licence to a SOLO licence.** It has no SOLO licence ID, so today's plan would list it as an *unlinked* portal licence and offer it as a link candidate. The admin line must be excluded from link candidates, and never reported as "missing from SOLO".
4. **One subscription, one licence.** The admin line belongs with its IntuiMetra licence: same company and subscription, same term and renewal date. It's priced on its own line.

The check-in findings in alerts.md §13.4 (the value a host reads differing from what the portal wrote) cover `<AdminUsers>` as well as `<LicenceType>`.

### 8.4 Daily check-in and device tracking (M21)

**Decided:** the **same daily call-home event as IntuiPay** applies to IntuiMetra and MetraGo, and it is what tracks their devices in the portal. **Recommended:** the admin fields and the extra findings below. It is the `LICENCE_CHECKIN` event in alerts.md §13.3:
- **Sender:** IFAgent, signed with the licence's `AlertsKey`.
- **Content:** a summary read from the local RIQ LicenceServer.
- **Timing:** sent once a day at a random time, queued while offline.

For IntuiMetra and MetraGo:
- **Sent from the datastore server**, where MetraGo and the LicenceServer run. That server gets IFAgent if it doesn't already have it, the "no IFAgent" case in §13.3. Each further install that has its own LicenceServer (e.g. a second viewer-only server) sends its own check-in as another host. Citrix servers running only IntuiMetra have no LicenceServer and send nothing: their sessions appear in the fixed server's check-in (§8.1a).
- **Floating fields for viewers**, as in §13.3: `peakConcurrent`, `distinctUsers`, `declined`.
- **Admin fields, added for IntuiMetra:** `adminUsers` as read, the most admin sessions in use at once that day, and the PC names those sessions came from. The IntuiMetra workstations then show up as devices in the portal too.
- **Portal findings** follow §13.4. On top of the floating ones (seats declined, peak use well below seats sold), there are:
  - admin sessions above `adminUsers`;
  - `adminUsers` as read differing from what the portal wrote;
  - a host that stops checking in.

- **Device counts are for information only.** The MetraGo devices recorded in the portal can outnumber the viewer quantity (§8.1). They must never trigger the allocated-licence finding "more clients in use than the licence quantity", or the device-excess invoicing in licence-dashboard.md (LD12/LD18). The product's seat type is Floating, and LD29 already keeps floating licences out of allocation.
- **IntuiMetra admin seats** are counted by session against `AdminUsers`, not by device.

The devices still appear in the portal's licence dashboard, so staff can see where IntuiMetra and MetraGo are used.

### 8.5 Floating-licence test plan

1. **Pool full:** the next user gets a clear "all seats in use" message showing who holds them, and an admin can force-release a seat.
2. **Browser closed without sign-out:** the seat frees after the idle timeout.
3. **MetraGo server restart:** leases are either restored or cleanly released, with no phantom seats.
4. **LicenceServer restart or outage:** existing sessions get a short grace period, and new sign-ins are refused.
5. **Time-zone and clock differences:** lease expiry still behaves correctly.
6. **Seat-count change:** the pool size follows SOLO Quantity after a licence refresh, and over-allocation is handled by the LicenceServer's existing reduction rule.
7. **`AdminUsers` set to 0 and back:** the designer endpoint refuses and then accepts again.

## 9. Open items

| # | Item |
|---|---|
| O-M1 | Do `metra.data_source` / `metra.dashboard_data_source` stay, now that data sources live in the dashboard XML (M10)? |
| O-M2 | Custom View table: extend or replace `metra.dashboard`? Add an "administrators only" owner type. Draft and published versions |
| O-M3 | MetraGo product name (working name) |
| O-M4 | MetraGo host: ASP.NET Core with the JS control, or Blazor with JS interop |
| O-M5 | Whether a local, offline designer mode is needed (M4) |
| O-M6 | Schema and table design for the integration endpoint registry; the VistaDB import |
| O-M7 | Idle-timeout default and grace period for floating seats |

## 10. Suggested build order

1. **Shared dashboard backend:** storage in `metra`, the `IntuiMetra` connection provider, and the policy.
2. **IntuiMetra shell** with the WebView2 web designer against the sample database. This is the spike that proves M2–M4.
3. **First reporting views** over the sample data, with comments.
4. **Validator** and headless preview export.
5. **Custom View table** and the manager in IntuiMetra.
6. **MetraGo viewer:** viewer-only, HTTPS, sign-in, floating seats.
7. **Automation engine:** scheduler, printing and export, run log.
8. **Input connectors** (Shopify first) and **output adapters** (Prism, RP).
9. **Agent tooling** on top of the validator.
10. **Licensing outside IntuiMetra:**
    - **SOLO:** add `<AdminUsers>1</AdminUsers>` to the IntuiMetra product's default Custom Data, and fill existing licences.
    - **RIQ LicenceServer (riqlicensing):**
      - read `<AdminUsers>` and count admin sessions as a second floating pool, separate from the viewer pool sized from `QuantityOrdered`;
      - report when the value is 0;
      - remote allocation by ClientID already exists (tested when it was built); confirm it works across the network for IntuiMetra on Citrix (§8.1a);
      - re-test the remote LicenceServer path (HermesServer's `LicenseServerUrl`) after the offline-first changes.
    - **Installer:** make the LicenceServer an optional package; IntuiMetra and MetraGo ask for a LicenceServer address when there's no local one.
    - **IFAgent / LicenceServer summary:** add the IntuiMetra admin fields to the daily check-in.
    - **Portal:** write `AdminUsers`, the special case in Synchronise with SOLO, and the check-in findings (§8.2–8.4).
