# Kavita Fork - Development Guidelines

## Repository Structure

This is a **fork** of [Kareadita/Kavita](https://github.com/Kareadita/Kavita).

- **origin**: `danielsiwiec/Kavita` (this fork)
- **upstream**: `Kareadita/Kavita` (original project)

## Branching Strategy

Keep commits minimal and focused to reduce merge conflicts with upstream. The goal is to maintain a small diff that can be easily rebased.

### Before Making Changes

```bash
# Fetch latest from upstream
git fetch upstream develop

# Rebase your branch on upstream/develop
git rebase upstream/develop
```

### After Making Changes

```bash
# Always rebase (not merge) to keep history clean
git fetch upstream develop
git rebase upstream/develop

# Force push after rebase
git push origin <branch> --force
```

### Building the Docker Image

**Always build the Docker image at the end of the rebasing process** to verify the merge compiles cleanly (both the Angular UI and the .NET API):

```bash
make build
```

If upstream adds or renames a .NET project, update the per-project `COPY *.csproj` lines in `Dockerfile.dev` so they match `Kavita.sln`, otherwise `dotnet restore` will fail.

## Commit Guidelines

1. **One commit per feature** - Put later changes of a feature into its commit with `git commit --fixup <commit>` and `git rebase -i --autosquash upstream/develop`. Then a rebase never stops at code that a later commit removes. The order only matters for Hardcover, which uses Auto Smart Filters, and for its reading progress and highlights, which come after Real Progress in Books
2. **Avoid modifying upstream files unnecessarily** - Only change what's needed for your feature
3. **Don't sync entire directories** - Cherry-pick specific changes to avoid overwriting upstream updates
4. **Check for upstream changes** before committing files that might have been updated upstream

## Common Pitfalls

### Entity/Migration Mismatches

When copying code from another local repo, be careful with:
- `API/Entities/` - Entity definitions must match migrations
- `API/Data/Migrations/` - Don't overwrite with older versions
- `DataContextModelSnapshot.cs` - Must be consistent with entity definitions

Always verify after syncing:
```bash
git diff upstream/develop -- API/Entities/
git diff upstream/develop -- API/Data/Migrations/DataContextModelSnapshot.cs
```

### Resolving Conflicts

When rebasing causes conflicts:
1. **Language files** (`*.json` in `assets/langs/`) - Take upstream version, then re-add the keys this fork adds to `en.json`, as taking upstream alone drops them. `git diff <old upstream commit> <old main> -- UI/Web/src/assets/langs/en.json` lists them
2. **openapi.json** - Take upstream version
3. **Your feature files** - Merge carefully, keeping your changes
4. **Entity/Migration files** - Prefer upstream unless you have specific schema changes

## Local Development Files

These files are specific to this fork and not in upstream:
- `Dockerfile.dev` - Local development Dockerfile
- `Makefile` - Build helper

## Useful Commands

```bash
# Check what's different from upstream
git diff upstream/develop --stat

# See commits ahead of upstream
git log upstream/develop..HEAD --oneline

# Interactive rebase to clean up commits before pushing
git rebase -i upstream/develop
```

---

## Fork Features

This section documents custom features implemented in this fork. Use this as reference during rebases to ensure features are preserved correctly.

### Documentation Guidelines for AI Agents

When implementing or modifying fork features, always update this section with:

1. **Purpose**: Why the feature exists and what problem it solves
2. **Files Modified**: All files touched, with paths relative to repo root
3. **Key Implementation Details**: Important code patterns, gotchas, and design decisions
4. **Code Snippets**: Include relevant snippets that capture the essence of the implementation
5. **Why Not Alternatives**: Document approaches that were tried and failed, so future agents don't repeat mistakes
6. **Dependencies**: Any external libraries or upstream features this depends on

### Immersive Mode (PDF Reader)

**Files Modified:**
- `UI/Web/src/app/pdf-reader/_components/pdf-reader/pdf-reader.component.ts`
- `UI/Web/src/app/pdf-reader/_components/pdf-reader/pdf-reader.component.html`
- `UI/Web/src/app/pdf-reader/_components/pdf-reader/pdf-reader.component.scss`

**Purpose:** Provides a distraction-free, fullscreen-like reading experience optimized for iOS/iPadOS where the native Fullscreen API is not supported. Hides all UI chrome and stretches the PDF to fill the full viewport width.

**Dependencies:** `ngx-extended-pdf-viewer` library (already in upstream)

---

#### Toolbar Changes

**Removed from `toolbarViewerRight`:** Hand tool, Select tool, Presentation mode, Scroll/Spread/Theme toggles, Secondary toolbar toggle

**Download disabled:** `[showDownloadButton]="false"` (upstream's `canDownload` and Ctrl+S `downloadHandler` are left in place)

**Added:** Immersive mode button with icon `fa-up-right-and-down-left-from-center`

> **Signals (since upstream 0.9.1.2x):** upstream converted the PDF reader to signals and dropped `ChangeDetectorRef`. In the fork, `immersiveMode` is a `signal(false)` and `zoomSetting` is upstream's `signal<string | number>`, so the snippets below read `this.zoomSetting = x` / `cdRef.markForCheck()` but the code uses `this.zoomSetting.set(x)` with no `cdRef`. Escape outside immersive mode calls upstream's `exitReader()` (rate/review prompt), not `closeReader()`. Restoring position after toggling uses `goToPage(savedPage)` plus the scroll-ratio restore.

---

#### Core Implementation

##### 1. Calibration-Based Zoom Calculation

**Why not `page-width`?** The PDF.js `page-width` zoom setting leaves small margins. To fill the viewport exactly, we calculate the precise zoom percentage.

**Algorithm:** derive the page's 100% width from its current width and PDF.js's `currentScale`, then zoom **once**:
```typescript
// calculateFullWidthZoom(), called 150ms after toggling so the immersive layout has applied
this.pageWidthAt100Percent = pageWidth / this.getPdfViewer().currentScale;
return Math.round((viewerContainer.clientWidth / this.pageWidthAt100Percent) * 10000) / 100;
```

**Always zoom through `applyZoom()`**, never `zoomSetting.set()` alone. After any scale change, ngx-extended-pdf-viewer ignores `[zoom]` changes for 500ms (`_isPdfJsZooming`) and never retries them. `applyZoom()` updates the signal and also sets `currentScaleValue` on the PDF.js viewer, which is not throttled.

##### 2. Zoom Button Handling

The `+`/`-` buttons must know the current numeric zoom even when `zoomSetting` is a string like `'page-width'`. The `getCurrentNumericZoom()` method provides this with multiple fallbacks:

```typescript
private getCurrentNumericZoom(): number {
  // 1. If already numeric, use directly
  if (typeof this.zoomSetting === 'number') return this.zoomSetting;

  // 2. Calculate from calibrated reference (most reliable)
  if (this.pageWidthAt100Percent > 0) {
    const pageElement = this.document.querySelector('.pdfViewer .page');
    const currentWidth = pageElement.getBoundingClientRect().width;
    return Math.round((currentWidth / this.pageWidthAt100Percent) * 100);
  }

  // 3. Use cached actualZoomPercent
  if (this.actualZoomPercent > 0) return this.actualZoomPercent;

  // 4. Try PDF.js API: window.PDFViewerApplication.pdfViewer.currentScale
  // 5. Try page viewport calculation
  // 6. Fallback: 100
}
```

##### 3. iOS Pinch Zoom Blocking

Safari on iOS ignores `touch-action: none` CSS. Must block at event level:

```typescript
private disablePinchZoom() {
  // Block Safari gesture events
  this.gestureStartHandler = (e: Event) => { e.preventDefault(); e.stopPropagation(); };
  this.gestureChangeHandler = (e: Event) => { e.preventDefault(); e.stopPropagation(); };

  // Block multi-touch
  this.touchStartHandler = (e: TouchEvent) => {
    if (e.touches.length > 1) { e.preventDefault(); e.stopPropagation(); }
  };
  this.touchMoveHandler = (e: TouchEvent) => {
    if (e.touches.length > 1) { e.preventDefault(); e.stopPropagation(); }
  };

  // Must use capture phase to intercept before PDF.js
  const options = { passive: false, capture: true };
  this.document.documentElement.addEventListener('gesturestart', this.gestureStartHandler, options);
  this.document.documentElement.addEventListener('gesturechange', this.gestureChangeHandler, options);
  this.document.documentElement.addEventListener('touchstart', this.touchStartHandler, options);
  this.document.documentElement.addEventListener('touchmove', this.touchMoveHandler, options);
  // Also add to document and body for coverage
}
```

**Critical:** Store handler references for removal in `enablePinchZoom()`. Clean up in `ngOnDestroy()` if leaving while immersive.

##### 4. Escape Key Handling

The Escape key behavior is context-aware: if in immersive mode, it exits immersive mode; otherwise, it closes the reader.

```typescript
// In constructor - register with KeyBindService
this.keyBindService.registerListener(
  this.destroyRef,
  () => this.handleEscape(),
  [KeyBindTarget.Escape],
);

// Handler method
handleEscape() {
  if (this.immersiveMode) {
    this.toggleImmersiveMode();
  } else {
    this.closeReader();
  }
}
```

##### 5. Floating Controls Placement

Controls are **outside** the main container to avoid being affected by CSS transforms:

```html
<!-- Inside container - gets immersive-active class -->
<div class="{{theme}}" [class.immersive-active]="immersiveMode" #container>
  <ngx-extended-pdf-viewer ... />
</div>

<!-- Outside container - not affected by immersive CSS -->
@if (immersiveMode) {
  <div class="immersive-controls">
    <button class="immersive-btn" (click)="zoomOut()">...</button>
    <button class="immersive-btn" (click)="zoomIn()">...</button>
    <button class="immersive-btn" (click)="toggleImmersiveMode()">...</button>
  </div>
}
```

##### 6. CSS Structure

Two-part CSS: direct class for container, `::ng-deep` for library internals:

```scss
// Direct styles on container element
.immersive-active {
  position: fixed !important;
  top: 0 !important; left: 0 !important; right: 0 !important; bottom: 0 !important;
  width: 100vw !important; height: 100vh !important;
  margin: 0 !important; padding: 0 !important;
}

// Deep styles for ngx-extended-pdf-viewer internals
::ng-deep .immersive-active {
  // #viewsManager is the sidebar (named #sidebarContainer in older pdf.js versions)
  .toolbar, #toolbarViewer, #secondaryToolbar, #viewsManager { display: none !important; }

  #viewerContainer {
    position: absolute !important;
    top: 0 !important; left: 0 !important; right: 0 !important; bottom: 0 !important;
    width: 100vw !important;
    // Vertical-only scrolling - see note below
    overflow-x: hidden !important; overflow-y: auto !important;
    touch-action: pan-y !important;
  }

  // Also constrain inner elements so iPad touch can't pan horizontally
  #viewer, .pdfViewer, .pdfViewer .page { touch-action: pan-y !important; }

  .pdfViewer .page { margin: 0 auto !important; border: 0 !important; box-shadow: none !important; }
}

// Floating controls - maximum z-index, semi-transparent
.immersive-controls { position: fixed; top: 12px; left: 12px; z-index: 2147483647; }
.immersive-btn { width: 40px; height: 40px; border-radius: 50%; background: rgba(0,0,0,0.5); }
```

##### 7. Vertical-Only Scrolling (iPad)

Immersive mode calibrates the page to fill the viewport width exactly, but `Math.round()` on the zoom can leave a sub-pixel of horizontal overflow. With `overflow-x: auto` this gave iPad users a small horizontal drag/pan. To lock scrolling to the vertical axis:

- `#viewerContainer { overflow-x: hidden; touch-action: pan-y; }` - `overflow-x: hidden` removes the horizontal scroll range entirely (the real guarantee); `touch-action: pan-y` tells iOS to only honor vertical pans.
- `touch-action: pan-y` is also applied to `#viewer`, `.pdfViewer`, and `.pdfViewer .page` because iOS applies `touch-action` based on the element actually under the finger (the page/canvas), not just the scroll container.

**Note:** Unlike `touch-action: none` for pinch (which iOS ignores - see below), `touch-action: pan-y` for restricting the pan *axis* is respected on modern iOS Safari. Even if it weren't, `overflow-x: hidden` alone prevents horizontal movement.

---

#### Why Not These Approaches (Failed Attempts)

1. **`pdfViewerComponent.currentZoomFactor`**: The `@ViewChild` approach to read zoom from the component was unreliable - often returned stale values.

2. **`PDFViewerApplication.pdfViewer.currentScale`**: The PDF.js global API was inconsistent, especially immediately after zoom changes.

3. **`page-width` zoom setting**: Leaves small margins on the sides - not true edge-to-edge.

4. **CSS `touch-action: none`**: Doesn't work on iOS Safari for pinch zoom.

5. **Zooming to 100% first to measure the page**: The second zoom to full width fell inside the library's 500ms window and was dropped, so the page stayed at 100%. Quick taps on `+`/`-` were lost the same way.

---

#### Translation Keys

Added to `UI/Web/src/assets/langs/en.json` under `pdf-reader`:
```json
"immersive-mode-alt": "Immersive Mode",
"exit-immersive-alt": "Exit Immersive Mode",
"zoom-in-alt": "Zoom In",
"zoom-out-alt": "Zoom Out"
```

---

#### Properties and Methods Summary

**Properties:**
- `immersiveMode: boolean` - Current state
- `previousZoomSetting: string | number` - Saved zoom for restore on exit
- `actualZoomPercent: number` - Cached numeric zoom value
- `pageWidthAt100Percent: number` - Calibration reference
- `gestureStartHandler`, `gestureChangeHandler`, `touchStartHandler`, `touchMoveHandler` - Event handler references for cleanup

**Methods:**
- `toggleImmersiveMode()` - Main toggle with calibration
- `handleEscape()` - Escape key handler: exits immersive mode if active, otherwise closes reader
- `applyZoom()` - Sets the zoom on both the signal and the PDF.js viewer
- `calculateFullWidthZoom()` - Zoom percentage that fills the viewport width
- `getCurrentNumericZoom()` - Multi-fallback zoom calculation
- `zoomIn()` / `zoomOut()` - Adjust by 10% (range 25-400%)
- `disablePinchZoom()` / `enablePinchZoom()` - iOS gesture blocking

---

### Local File Cache (PDF Reader)

**Files Modified:**
- `UI/Web/src/app/_services/file-cache.service.ts` (new)
- `UI/Web/src/app/_services/reader.service.ts`
- `UI/Web/src/app/pdf-reader/_components/pdf-reader/pdf-reader.component.ts`
- `UI/Web/src/app/pdf-reader/_components/pdf-reader/pdf-reader.component.html`

**Purpose:** Caches downloaded PDF files locally in IndexedDB so that re-opening a previously read file loads instantly from cache instead of re-downloading from the server. Works in web browsers and PWA (including iOS/iPadOS).

**Dependencies:** Uses the browser's native IndexedDB API (no external libraries). Follows the same pattern as the existing `DownloadStorageService`.

---

#### Architecture

**Why IndexedDB (not Cache API or Service Worker)?**
- Kavita has no service worker; Cache API is tightly coupled to Request/Response pairs
- The PDF viewer (`ngx-extended-pdf-viewer`) accepts `ArrayBuffer` as `[src]`, so we fetch the blob ourselves and pass it directly
- IndexedDB already has precedent in the codebase via `DownloadStorageService`

**Why a separate database (`kavita-file-cache`) instead of reusing `kavita-downloads`?**
- `kavita-downloads` stores download queue metadata (status, labels, progress)
- The file cache stores large binary blobs with LRU eviction metadata
- Mixing them would complicate both schemas

---

#### FileCacheService

**Database:** `kavita-file-cache`, object store: `cached-files`, keyPath: `key`

**Schema per entry:**
```typescript
interface CachedFileEntry {
  key: string;            // e.g., "pdf:123"
  blob: Blob;             // the file data
  size: number;           // blob.size in bytes
  mimeType: string;       // e.g., "application/pdf"
  cachedAt: string;       // ISO timestamp
  lastAccessedAt: string; // ISO timestamp, updated on every read
}
```

**Public API:**
- `get(key: string): Promise<Blob | null>` - Retrieves cached blob, updates `lastAccessedAt`. Returns `null` on miss.
- `put(key: string, blob: Blob, mimeType: string): Promise<void>` - Stores blob, runs LRU eviction if over budget.
- `delete(key: string): Promise<void>` - Removes a specific entry.
- `clear(): Promise<void>` - Wipes entire cache.
- `getTotalSize(): Promise<number>` - Returns total bytes cached.

**Eviction:** LRU by `lastAccessedAt`. Max total size: 500 MB. On every `put()`, if total exceeds budget, oldest entries are evicted until under limit.

**iOS PWA considerations:** All IndexedDB operations are wrapped in try/catch. On failure (quota exceeded, etc.), the app degrades gracefully to network-only mode without breaking.

---

#### PDF Reader Integration

##### Flow: Cache Hit
```
loadPdf() → fileCacheService.get("pdf:{chapterId}")
  → hit → blob.arrayBuffer() → pdfSrc = ArrayBuffer
  → ngx-extended-pdf-viewer renders from memory (no network request)
```

##### Flow: Cache Miss
```
loadPdf() → fileCacheService.get("pdf:{chapterId}")
  → miss → readerService.downloadPdfBlob(chapterId)
  → blob.arrayBuffer() → pdfSrc = ArrayBuffer (renders immediately)
  → fileCacheService.put("pdf:{chapterId}", blob) (background, non-blocking)
```

##### Flow: Error Fallback
```
loadPdf() → fetch fails → pdfSrc = URL string (original behavior)
  → ngx-extended-pdf-viewer fetches URL directly
```

##### Key Implementation

**ReaderService** - new method:
```typescript
downloadPdfBlob(chapterId: number): Observable<Blob> {
  const url = this.downloadPdf(chapterId);
  return this.httpClient.get(url, { responseType: 'blob' });
}
```

**PdfReaderComponent** - new property and method:
```typescript
pdfSrc: string | ArrayBuffer | undefined;

private async loadPdf(): Promise<void> {
  const cacheKey = `pdf:${this.chapterId}`;

  // Try cache first
  const cached = await this.fileCacheService.get(cacheKey);
  if (cached) {
    this.pdfSrc = await cached.arrayBuffer();
    return;
  }

  // Cache miss: fetch, render, then cache in background
  this.readerService.downloadPdfBlob(this.chapterId).subscribe({
    next: async (blob) => {
      this.pdfSrc = await blob.arrayBuffer();
      await this.fileCacheService.put(cacheKey, blob, 'application/pdf');
    },
    error: () => {
      // Fallback to URL (original behavior)
      this.pdfSrc = this.readerService.downloadPdf(this.chapterId);
    }
  });
}
```

**HTML** - changed `[src]` binding:
```html
<!-- Was: [src]="readerService.downloadPdf(this.chapterId)" -->
<!-- Now: -->
@if (pdfSrc) {
  <ngx-extended-pdf-viewer [src]="pdfSrc" ... />
}
```

The `@if (pdfSrc)` guard prevents the viewer from rendering before the PDF data is ready (whether from cache or network).

> **Current implementation (signals + continuous reading):** upstream made `pdfSrc` a `computed` from the `chapterId` signal and now swaps chapters in place (Next/Prev chapter without leaving the reader). The fork replaces that `computed` with a writable `pdfSrc = signal<string | ArrayBuffer | undefined>(undefined)` bound as `[src]="pdfSrc()"` (no `@if` gate), and `init()` calls `loadPdf(chapterId)` so **every** chapter load/swap goes through the cache, not just the first. `loadPdf` drops its result if `this.chapterId()` changed while IndexedDB was being read. On a miss it sets the URL immediately and caches the blob in the background, as described below.

---

#### Critical UX Requirement: No Loading Regression

The viewer **must** start rendering immediately when a PDF is opened - the user should see pages streaming in with a progress bar, just like the original URL-based behavior. The cache should be invisible to the user on first load.

**How this is achieved:**
- **Cache hit**: `pdfSrc` is set to the cached `ArrayBuffer` - viewer renders instantly from memory
- **Cache miss**: `pdfSrc` is set to the **URL string** immediately (preserving original streaming behavior), while a background fetch populates the cache for next time
- The background caching fetch is fire-and-forget and does not affect the current render

**What NOT to do:**
- Do NOT gate the viewer behind `@if (pdfSrc)` or any guard that waits for the blob to fully download - this causes the viewer to show a blank loading state until the entire file is fetched
- Do NOT replace the URL with a blob on cache miss - let the viewer stream from the URL directly

---

#### Why Not These Approaches

1. **HTTP cache headers only**: The backend already returns 1-hour cache headers, but browser HTTP cache is unreliable for large files, doesn't work well offline, and is opaque (can't control eviction or inspect contents).

2. **Service Worker + Cache API**: Would require adding `@angular/service-worker` and `ngsw-config.json` - a much larger change with complex configuration. IndexedDB achieves the same result with less infrastructure.

3. **Passing URL to viewer and relying on browser cache**: The default behavior. Doesn't guarantee caching, can't work offline, and the user has no visibility or control over what's cached.

---

### Disable Authentication (Auto-Login)

**Files Modified:**
- `Kavita.Common/Configuration.cs`
- `Kavita.Server/Controllers/AccountController.cs`
- `UI/Web/src/app/_services/account.service.ts`
- `UI/Web/src/main.ts`
- `UI/Web/src/app/registration/user-login/user-login.component.ts`

**Purpose:** Allows running Kavita without a login screen for trusted single-user / LAN deployments. Controlled by the `KAVITA_DISABLE_AUTH` environment variable. When enabled, the UI auto-logs in as the default admin and never shows the login page.

**Dependencies:** None (uses the existing JWT auth system).

---

#### How to Enable

Set the env var on the container (e.g. in the `arr` compose stack's `kavita` service):

```yaml
environment:
  - KAVITA_DISABLE_AUTH=true   # also accepts "1"
```

It is **off** unless the variable is `true`/`1`. Leaving it unset preserves stock behavior.

> ⚠️ **Security:** When enabled, anyone who can reach the server gets full admin access without credentials. Only use on a trusted network or behind another auth layer.

---

#### Design: Auto-Login (not middleware bypass)

The feature works **with** the existing JWT system rather than bypassing `[Authorize]`. When enabled, the server issues a real JWT for the default admin on request. This keeps every `User.GetUserId()` / role check / `CurrentUser` lookup working unchanged — there is no anonymous code path through authorized endpoints.

**Why not bypass the authentication middleware?** Allowing anonymous access to `[Authorize]` endpoints would leave the entire codebase assuming a populated user context (`UserId`, roles, preferences) that wouldn't exist, causing null-refs and subtle breakage. Auto-login sidesteps all of that.

---

#### Backend

**`Configuration.cs`** - env-var-only flag (never written to `appsettings.json`):
```csharp
public static bool DisableAuthentication => GetDisableAuthentication();

private static bool GetDisableAuthentication()
{
    var value = Environment.GetEnvironmentVariable("KAVITA_DISABLE_AUTH");
    if (string.IsNullOrWhiteSpace(value)) return false;
    value = value.Trim();
    return value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1";
}
```

**`AccountController.cs`** - two `[AllowAnonymous]` endpoints:
- `GET account/authentication-disabled` → `bool` - lets the UI know whether to auto-login.
- `POST account/auto-login` → `UserDto` - gated by `Configuration.DisableAuthentication` (returns 401 when off, so it is inert by default). Fetches the first-created admin via `unitOfWork.UserRepository.GetDefaultAdminUser(...)` and returns tokens through the existing `ConstructUserDto(...)` helper - identical shape to `Login`.

`GetDefaultAdminUser` uses `FirstAsync` and **throws** if no admin exists, so the call is wrapped in try/catch and returns 401 when there is no admin yet.

---

#### Frontend

**`account.service.ts`** - `isAuthenticationDisabled()` (GET flag) and `autoLogin()` (POST, calls `setCurrentUser` on success - same as `login()`).

**`main.ts` (`bootstrapUser`, APP_INITIALIZER)** - after the OIDC/refresh chain, if there is still no session, check the flag and auto-login. This runs before the app renders, so the login page never flashes on normal loads:
```typescript
switchMap(() => {
  if (accountService.currentUser()) return of(null);
  return accountService.isAuthenticationDisabled().pipe(
    switchMap(disabled => disabled ? accountService.autoLogin() : of(null)),
    catchError(() => of(null))
  );
}),
```

**`user-login.component.ts`** - covers the case where the login page is reached anyway (e.g. after a token-expiry logout): an `effect` triggers `autoLogin()` when `authDisabled()` is true and `skipAutoLogin` is not set, guarded by `autoLoginTriggered` to avoid duplicate calls. `showPasswordLogin` hides the form while auto-login is in flight. `?skipAutoLogin=true` still lets an admin reach the password form manually.

---

#### Why Not These Approaches

1. **Bypassing JWT middleware / `[AllowAnonymous]` everywhere:** Breaks the populated-user-context assumption throughout the backend (see Design above).
2. **Storing the flag in `appsettings.json`/ServerSettings:** The request was specifically an env var, and an env var keeps it deployment-controlled and out of the DB/UI where a user might accidentally toggle it.
3. **Hardcoding a fake/anonymous user client-side:** The backend still validates JWTs, so a fabricated client user would be rejected on every API call. A real admin token is required.

### Ratings out of 5

**Purpose:** Shows ratings from 0 to 5 with one decimal, like Hardcover does. Upstream shows them in percent, and gives 62.400000000000006 % for some averages.

**Files Modified:** `UI/Web`: `external-rating.component.ts`, `external-rating.component.html`, `rating-modal.component.ts`, `rating-modal.component.html`, `review-card.component.ts`, `review-card.component.html`, `en.json`

Only the display changes. The user's own rating is stored as 0 to 5, and the averages of Kavita and Kavita+ as 0 to 100, so those are divided by 20. The filter on the Kavita+ rating still takes percent, as saved filters contain it.

### Hardcover

**Purpose:** Connects the default admin's library with their [Hardcover](https://hardcover.app) account. Five independent switches: **Sync Ratings** fills Kavita's own ratings with the averages on Hardcover and links to the page of each book, **Sync Genres** replaces the genres of books, **Sync Want to Read** keeps the Want to Read shelf and Want To Read the same in both directions, **Sync Reading Progress** tells Hardcover what the user is reading, how far they are, and what they finished, and **Sync Highlights** adds what the user highlights to their reading journal there. All run once a day, and the last two every hour. Works without Kavita+, and is not related to the Hardcover connection of Kavita+ under Settings > Connections. Goodreads has a similar page with less in it, see below.

**Files Added:**
- `Kavita.Services/Hardcover/HardcoverService.cs`, `HardcoverClient.cs` - the key and switches, and requests to the API
- `Kavita.Services/Hardcover/HardcoverSyncService.cs`, `HardcoverSyncState.cs`, `HardcoverStateFile.cs` - a run of the sync, and what it remembers
- `Kavita.Services/Hardcover/HardcoverBookFinder.cs` - finding library books on Hardcover
- `Kavita.Services/Hardcover/HardcoverWantToReadSync.cs`, `HardcoverShelf.cs` - Want to Read, and the shelf
- `Kavita.Services/Hardcover/HardcoverProgressSync.cs` - reading progress
- `Kavita.Services/Hardcover/HardcoverHighlightSync.cs`, `HardcoverJournal.cs` - highlights: a run, and the quotes in the journal
- `Kavita.Services/BookSync/` - shared with the sync with Goodreads:
  - `BookSyncSettings.cs`, `BookSyncState.cs`, `SyncStateFile.cs`, `SyncLock.cs` - settings, what a sync remembers, and one of them at a time
  - `BookMatcher.cs`, `BookTitle.cs`, `BookAuthor.cs`, `BookText.cs`, `FoundBook.cs` - whether two titles and authors are the same book
  - `RatingWriter.cs`, `BookLink.cs` - ratings and links
  - `GenreWriter.cs`, `GenrePicker.cs` - genres, and picking those which readers agree on
  - `WantToReadPlan.cs`, `WantToReadList.cs`, `TrackedBook.cs` - Want to Read: deciding what to change, and the list in Kavita
  - `ReadingProgressReader.cs` - what the user is reading in Kavita
  - `LooseJson.cs`
- `Kavita.API/Services/IHardcoverService.cs`, `IHardcoverSyncService.cs`, `Kavita.Server/Controllers/HardcoverController.cs`
- `Kavita.API/Repositories/ILibraryBookRepository.cs`, `Kavita.Database/Repositories/LibraryBookRepository.cs`
- `Kavita.Models/DTOs/Hardcover/`
- `Kavita.Services.Tests/Hardcover/`, `Kavita.Services.Tests/BookSync/`
- `UI/Web/src/app/admin/manage-hardcover/`, `_services/hardcover.service.ts`, `_models/hardcover.ts`, `_helpers/background-sync.ts`

**Files Modified (upstream files, kept to a few lines each):**
- `Kavita.Models/Entities/Enums/ServerSettingKey.cs`, `Kavita.Database/Seed.cs` - the server settings `HardcoverSettings` (1001) and `HardcoverSharedShelf` (1003). The numbers stay clear of the keys upstream adds, and 1000 belonged to an earlier sync with Goodreads
- `Kavita.Services/TaskScheduler.cs`, `Kavita.Models/Constants/TaskSchedulerConstants.cs` - daily and hourly job
- `Kavita.Services/BookService.cs` - `ApplyIdentifiers()` turns the Goodreads Id of an EPUB into a web link, which is the best way to find a book on Hardcover
- `Kavita.Services/Extensions/ApplicationServiceExtensions.cs` - registrations
- `UI/Web`: `preference-nav.component.ts`, `settings.component.ts`, `settings.component.html`, `en.json` - the settings page
- `UI/Web`: `image.service.ts`, `assets/images/ExternalServices/Goodreads.png` - the icons of links to Hardcover and Goodreads, without asking those sites

#### How to Enable

Settings > Server > Hardcover. Create a key with the link on the page, and paste it. Keys expire after the time chosen on Hardcover. Every change of a switch starts a run. The log has one line for each: `Synced with Hardcover ...`, `Synced Want to Read with Hardcover ...`, `Sent reading progress to Hardcover ...`, and `Sent highlights to Hardcover ...`. Books scanned before this feature existed need one forced library scan to pick up their Goodreads Ids.

The settings are JSON in one server setting, like the Kobo defaults, so there is no migration.

#### A Run

1. Look up books that are new, have corrected metadata or a new Goodreads Id, or were last checked 30 days ago. The first run over 700 books takes four minutes, and saves as it goes. After 5 failures in a row it gives up, and the next one continues there.
2. Write ratings, links and genres for what is known by now.
3. Send new reading progress.
4. Compare Want to Read. It comes after the progress, as a book leaves the shelf when the user starts it.
5. Send new, changed and removed highlights.

The hourly run only does steps 3 and 5, and looks up books they need that are new. Without new progress and highlights it asks Hardcover for nothing.

Only one run goes at a time. A switch that is changed during a run makes it start over at the end.

#### Finding Books

- Books are looked up 100 at a time by their Hardcover Id if an earlier run found it, then by the Goodreads Id in their web links, then by ISBN. The rest are searched one by one by title and author.
- ISBNs in files can belong to another book: an "Astrophysics for People in a Hurry" had the one of "Baron Wenckheim's Homecoming". So the title has to match as well.
- Goodreads Ids can be wrong too: a "Clean Craftsmanship" had the one of "Clean Code". But a different title may also be a translation. When titles have little in common, the search by title goes first, and the Id only counts if that finds nothing. The same goes for books without genres, which are mostly duplicates nobody uses.

Titles and authors are compared from strict to lenient, and the first rule which finds a book wins:

1. Author and full title.
2. Author and main title, where one side has no subtitle or both share most of its words. Editions reword subtitles ("A Brief History of Tomorrow"), but "Dune: House Atreides" and "Dune: House Harkonnen" are different books.
3. Author, where the title is a named part of the other: "The Lord of the Rings: The Two Towers".
4. Author and nearly the same title: other spelling, other word order, or cut off. All numbers have to agree, so "Metro 2033" is not "Metro 2034".
5. Full title alone, for a single book series without an author. Magazines have no author either, but have several issues.

Rules 2 to 4 give up when several different books fit. Authors match in any order, with initials, titles ("Senator"), and names split over several entries. The series name is only used when a book has no title of its own, and "The Hunger Games" never matches "The Hunger Games: Catching Fire".

#### Ratings

- Every book gets its own average, and a series gets the average of its books. **Averages of fewer than 3 ratings are ignored**: those of a single one were 0.9 stars away from Goodreads, and those of 20 and more 0.2.
- The page of the book goes into the web links, which Kavita shows next to the rating, in place of a link to Goodreads. **A scan resets the links of a book to those in its file**, so every run puts missing ones back. A series only gets the link when it is a single book, and keeps what the user changes there.
- **Whole and half stars are the user's own and are kept**, because that is all the star picker in Kavita can give. Anything in between is an average, no matter where it came from, and gets replaced. What the sync itself wrote is replaced as well, and what the user cleared stays empty.
- Books that are not on Hardcover, or have too few ratings there, keep what they have, like an average from Goodreads. Ratings are never removed.

#### Genres

- Readers type genres freely: 650 books had 621 of them. `GenrePicker` only cleans them up a little: it splits combined ones ("Thriller & Suspense"), merges spellings ("Sci-fi", "Thrillers"), and drops words like "General" and "Ebooks". "Science Fiction Fantasy" has no separator, so it only goes away next to one of the two, and only because both are more common than it. The rest is up to the readers: a genre counts when at least two of them picked it, or when 1% of the library has it. When none of a book's genres do, all of them count, as it may be the first of its kind.
- **There is no list of known genres, on purpose.** Matching keywords to 30 names put a book about twelve-step programs under "Programming & Tech", and could not know the genres of future books.
- A book gets up to three, with at least a quarter of the votes of its top genre. When votes are the same, the genre that is more common in the library wins. A series gets the ones its books have most in common.
- **New genres are locked**, or the next scan would replace them with those in the file. Genres the user locked or changed afterwards stay, and so do those of books which have none on Hardcover.
- **The original genres are kept in `config/hardcover-sync.json`**, and turning the sync off puts them back and unlocks them. Without this file that is not possible, and what the sync wrote counts as locked by the user. Genres are shared between books, so a name the sync wrote differently, like "Self-Help" for "self help", keeps the new spelling.

#### Want to Read

Kavita lists series and Hardcover shelves books, so a series belongs on the list while at least one of its books is on the shelf. The sync remembers which books both sides had in common after the last run, and compares each side with that:

| Since the last run | What happens |
|---|---|
| A book in the library is new on the shelf | Its series is added in Kavita, unless the book is finished |
| A series is new in Kavita | Its first unread book is shelved, unless the user already tracks it on Hardcover with any status, also as a duplicate with another Id |
| The last shelved book of a series left the shelf | The series is removed in Kavita, also when the user is now reading it |
| A series was removed in Kavita | Its books are removed from Hardcover, unless they are finished, or have a rating, review or notes, or are marked as owned |

- **The first run only adds**, and so does the first one after the switch was off, or with the key of another account.
- **What both had in common is in the database** (`HardcoverSharedShelf`), not in the state file. Otherwise restoring a backup of the database would look like the user removed series, and empty the shelf.
- Kavita takes finished series off the list by itself, and a series can leave the library. Neither changes the shelf.
- If Hardcover shows no books at all although it did before, nothing is changed.
- Changes on Hardcover are remembered one by one, and what fails is tried again by the next run.
- **Never try this out with a real key**, as it changes the account. The tests simulate a shelf that remembers changes.

#### Reading Progress

Only goes from Kavita to Hardcover. The percentage is the one Kavita shows (see Real Progress in Books), so reading on a Kindle counts as well. `hardcover-sync.json` remembers what was sent, and a book is only looked at again when that changes:

| On Hardcover | In progress in Kavita | Finished in Kavita |
|---|---|---|
| Not there, or Want to Read | Currently Reading, with the day it was started | Read, with both days |
| Currently Reading | Further along, never back | Read, with the day it was finished |
| Paused, Did Not Finish | Currently Reading, but only when the user has read on since the last run | The same, but Read |
| Read | Nothing | Nothing |

- **Below 1% nothing is sent**, as having a look at a book does not mean reading it.
- **A book that was only marked as read gets no dates.** Kavita generates a reading session for it, so the finish date comes from the last real session that reached the end. Otherwise marking old books would put them all in this year's reading on Hardcover. It dates every book that becomes Read today, so the sync removes that date again.
- **What the user changes on Hardcover stays**, also when they remove the book there, until they read on in Kavita.
- Reading a book again is left to the user, because Kavita can't tell that from looking something up in it.
- Hardcover calculates its percentage from the pages of the edition, so these are sent too. A read is a separate entry below the book, and changing the status adds or finishes one, so the book is read again after that.
- Of several copies in the library the furthest one counts. Books that are not on Hardcover, like magazines, are left out.

#### Highlights

Only goes from Kavita to Hardcover, for every annotation of the user in a book, no matter if it was made in Kavita, on a Kobo or in KOReader. Each becomes a quote in the reading journal, with the day it was made, and the page if Hardcover knows how many the edition has. The note goes below the text, as a quote has only one.

- **Quotes are private**, also when the profile is public. An update only sends the text, so the user can show a quote to others on Hardcover.
- `hardcover-sync.json` remembers which highlight became which quote, and what was sent. A highlight that is changed or removed in Kavita is changed or removed there.
- **When a book leaves the library, its quotes stay.** Kavita loses the highlights with it.
- **What the user removes on Hardcover stays removed**, and quotes they wrote there are never changed. When a highlight has the same text as one of these, it is not sent.
- Before sending anything the quotes on Hardcover are read, so nothing is added twice without the state file, or when an answer got lost. Those of the sync have `"source": "Kavita"` in their `custom` field. Hardcover drops it from `metadata`, where it only keeps the position.
- Turning it off keeps the quotes. Each one is a request, so the first run with a hundred of them takes two minutes, and stops when it is turned off.
- The documentation of the API is at https://github.com/hardcoverapp/hardcover-docs, in `src/content/docs/api`.

**Never try this out with a real key** either.

#### The Key

- **The API never returns the key**, only whether there is one, as `KAVITA_DISABLE_AUTH` makes every visitor an admin. It is stored as plain text in the database, like the SMTP password, and is scrubbed from debug exports.
- A key is only saved once Hardcover accepted it, so a typo never replaces a working key. It is checked with a search of the catalog, so a key that may only do that is accepted, and a missing permission for the shelf shows up below its switch.
- It needs `read:catalog`, and `read:me:content`, `read:library` and `write:library` for Want to Read and reading progress. Highlights need `read:journal` as well.
- A wrong key answers with 401. A key without the permission answers with 403 and `insufficient_scope`, and any other 403 is a blocked request.
- A free account may send 60 requests a minute, 10 at once, and 5,000 a day. `HardcoverClient` waits a second between requests. The API is in beta.

#### Why Not These Approaches

- **Extending `WantToReadSyncService`** - it needs a Kavita+ license and talks to the Kavita+ API.
- **`RatingService`** - it scrobbles every rating to Kavita+ providers.
- **`ExternalRating`, where Kavita+ keeps public ratings** - Kavita only shows those with a Kavita+ license.
- **`SeriesRepository.MatchSeriesAsync`** - matches on series name only. It missed half of the books in a test and gave wrong matches for series named after their first book.
- **A database table or preference column** - needs a migration, which would conflict with upstream's `DataContextModelSnapshot.cs` on most rebases.
- **`FlurlConfiguration.ConfigureClientForUrl`** - turns off TLS certificate validation.

### Goodreads

**Purpose:** The same as Hardcover, as far as Goodreads lets other programs. It gave out its last API key in 2020, so this reads what it shows to everyone. Four independent switches, on their own page in the settings:

| | Hardcover | Goodreads |
|---|---|---|
| Ratings and links | Yes | Yes |
| Genres | Yes | Yes |
| Want to Read, from there to Kavita | Yes | Yes, up to 200 books |
| Want to Read, from Kavita to there | Yes | Listed for the user to do |
| Started and finished books | Yes | Listed for the user to do |
| Reading percentage | Yes | No |
| Highlights | Yes, as private quotes | No, quotes there are always public |

It runs once a day, and also works without a Hardcover account.

**Files Added:** (what it shares with Hardcover is in `Kavita.Services/BookSync/`, see there)
- `Kavita.Services/Goodreads/GoodreadsService.cs`, `GoodreadsUserId.cs`, `GoodreadsClient.cs` - the profile and switches, and requests to the website
- `Kavita.Services/Goodreads/GoodreadsSyncService.cs`, `GoodreadsSyncState.cs`, `GoodreadsStateFile.cs` - a run of the sync, and what it remembers
- `Kavita.Services/Goodreads/GoodreadsBookFinder.cs` - finding library books, with the search box and the page of a book
- `Kavita.Services/Goodreads/GoodreadsShelfReader.cs`, `GoodreadsWantToReadSync.cs` - the shelves, and Want to Read
- `Kavita.Services/Goodreads/GoodreadsToDoList.cs`, `GoodreadsImportFile.cs` - what the user has to do on Goodreads
- `Kavita.API/Services/IGoodreadsService.cs`, `IGoodreadsSyncService.cs`, `Kavita.Server/Controllers/GoodreadsController.cs`
- `Kavita.Models/DTOs/Goodreads/`
- `Kavita.Services.Tests/Goodreads/`
- `UI/Web/src/app/admin/manage-goodreads/`, `_services/goodreads.service.ts`, `_models/goodreads.ts`

**Files Modified:** the same upstream files as for Hardcover. The server settings are `GoodreadsSettings` (1004) and `GoodreadsSharedShelf` (1005).

#### How to Enable

Settings > Server > Goodreads. Ratings and genres need nothing else. The rest needs the address of a profile whose shelves anyone can see.

#### Reading Goodreads

- **The search box** (`/book/auto_complete`) knows the average rating and the author, but no genres and no ISBN. Some ISBNs always make it fail.
- **The page of a book** comes with the data it was made from as JSON, with up to ten genres, the most popular first, and the ISBN. It is close to a megabyte. **At times Goodreads only shows pages to browsers**, with status 202 and nothing in it, which cleared after ten quiet minutes. It also answers with 503 now and then, so the next request waits for half a minute. After one bot check or three other failures in a row, a run makes do with the search, and the next one tries the missing pages again. In a trial 289 pages came through before that. So ratings never depend on it, and genres that are not known yet leave those of the book alone.
- **Shelves** come from the widget Goodreads offers for other websites, 100 books at a time and without paging. Reading a shelf from both ends covers 200. It caches by `widget_id` and then ignores the other parameters, so this has to be a new one every time. The RSS feeds of shelves no longer exist.
- `GoodreadsClient` says that it is Kavita, waits 1.5 seconds between requests, and never pretends to be a browser. The first run over 700 books takes half an hour to an hour, and saves as it goes. Without ratings and genres, only books the user reads or wants to are looked up.
- `SyncLock` is only held in between, so that the sync with Hardcover does not have to wait for that.

#### Ratings and Genres

- **Only one service can fill them.** Turning them on for Goodreads turns them off for Hardcover, and the other way round. `BookSyncSettings` does that for both pages.
- **The new one takes over what the other wrote** (`BookSyncState.TakeOver`): ratings, links, and the original genres. Otherwise these would look like the user's own, and stay.
- Genres of Goodreads have no votes, but their order says who has more. `GoodreadsBookFinder` turns that into votes for `GenrePicker`, so the rest is the same as for Hardcover.
- The sync with Hardcover replaces the links to Goodreads that came with the files. It remembers their Ids, so this one looks there as well.

#### Changes for Goodreads

`GoodreadsToDoList` compares Kavita with the shelves as they were last read, and the settings page shows the difference with a link to each book. A change leaves the list by itself once the shelves show it, or when the user ignores it.

- Want to Read uses the same plan as Hardcover, and what that would change there goes on the list. **Of a shelf with more than 200 books, a missing one counts as still there**, so nothing is removed in Kavita for it.
- Finished books are to be marked as read, and those of which the user has read 1% as currently reading. Reading a book again changes nothing.
- **The import file** has the columns and dates of an export from Goodreads. It needs ISBNs, and only uses the one on the page of the book, as files can carry the one of another. When another edition is on the shelf, the book is left out, or it would be there twice. The import page does not say what it does with books that are already on another shelf.

#### Why Not These Approaches

- **Changing shelves for the user** - programs that do it use the cookies of a signed in browser, and imitate that browser to get past the bot check. Kavita would have to keep something that opens the whole account, and it stops working whenever Goodreads changes the check.
- **Goodreads on the Kindle** - its own app can change shelves, but only for books from Amazon.
- **Quotes for highlights** - anyone can see them.

### Auto Smart Filters

**Purpose:** Kavita makes one smart filter for each of the most popular genres of a user, 10 unless changed, one with the best rated series and one with those the user is reading, in place of the smart filters the user made. Independent of Hardcover, but works best with its genres. Works without Kavita+.

**Files Added:**
- `Kavita.Services/AutoSmartFilterService.cs`, `Kavita.API/Services/IAutoSmartFilterService.cs`, `Kavita.Server/Controllers/AutoSmartFilterController.cs`
- `Kavita.Models/DTOs/Dashboard/AutoSmartFilterDto.cs`
- `Kavita.Services.Tests/AutoSmartFilterServiceTests.cs`
- `UI/Web/src/app/sidenav/_components/manage-auto-smart-filters/`, `_services/auto-smart-filter.service.ts`, `_models/auto-smart-filters.ts`

**Files Modified (upstream files, kept to a few lines each):**
- `Kavita.Server/Controllers/FilterController.cs` - refuses to add, change, rename or delete smart filters while it is on
- `Kavita.Models/Entities/Enums/ServerSettingKey.cs`, `Kavita.Database/Seed.cs` - the `AutoSmartFilterSettings` server setting, number 1002
- `Kavita.Services/TaskScheduler.cs`, `Kavita.Models/Constants/TaskSchedulerConstants.cs`, `Kavita.Services/Extensions/ApplicationServiceExtensions.cs` - daily job and registration
- `UI/Web`: `manage-customization.component.ts`, `manage-customization.component.html`, `en.json` - the switch
- `UI/Web`: `manage-smart-filters.component.ts` - hides Rename and Delete
- `UI/Web`: `metadata-filter.component.ts`, `metadata-filter.component.html` - hides the name and Save in the filter panel

#### How to Enable

Settings > Customize > Smart Filters.

#### How It Works

- Every user has their own switch, like their own smart filters. They share one server setting as JSON by user Id, so there is no migration.
- **Turning it on deletes the smart filters of the user**, together with their places on the home page and side nav. The page asks first and names them. They can't be brought back.
- Popularity is the number of series with the genre, in libraries the user has access to.
- **Best Rated goes to the top of the home page by itself**, but only when its filter is new, so the user can move or remove it. It has all series the user or the Hardcover sync rated, best first, and exists as soon as there is one. Genre filters are not added to the home page.
- **Currently Reading goes to the top of the side nav** in the same way. It has every series that is started but not finished, the last read first, also those that are too old for On Deck. It is always there, even when nothing is being read, so it keeps its place.
- The filters are updated once a day and after every genre sync. One whose genre is still popular is kept, so it stays on the home page. It gets the current Id of its genre, because a genre that is no longer used is deleted and gets another Id later.
- Turning it off leaves the filters to the user, who can change them again.

### Ratings on Tiles

**Purpose:** Shows the rating of series and books on their tiles, on the home page and everywhere else, out of 5 like on the detail pages. It is Kavita's own rating of the logged-in user, which the Hardcover sync fills with averages. Tiles without a rating show nothing. No setting, and no Kavita+ needed.

**Files Added:**
- `Kavita.Database.Tests/Repositories/TileRatingTests.cs`

**Files Modified (upstream files, kept to a few lines each):**
- `UI/Web`: `entity-card.component.ts`, `entity-card.component.html`, `entity-card.component.scss`, `en.json` - the badge
- `UI/Web`: `card-configuration.ts`, `card-config-factory.service.ts` - `ratingFunc`, which tells where each kind of tile has its rating
- `UI/Web`: `chapter.ts`, `series-group.ts` - `userRating`
- `Kavita.Models/DTOs/ChapterDto.cs`, `Kavita.Models/AutoMapper/AutoMapperChapterProfile.cs` - books in a series had no rating in the API
- `Kavita.Models/DTOs/Dashboard/GroupedSeriesDto.cs`, `Kavita.Database/Repositories/SeriesRepository.cs` - neither had Recently Updated Series

A volume shows the average of its rated books. Collections, reading lists and bookmarks have no rating.

### Books Finished in KOReader

**Purpose:** Marks a book as read when KOReader is on its last page. KOReader counts from 1 and sends "page 349 of 349", which Kavita takes as 348 pages read, so no book was ever finished. The position can't tell the last page of an EPUB from the start of its last chapter, but the percentage next to it can: it is exactly 1 at the end.

**Files Added:**
- `Kavita.Services.Tests/KoreaderServiceTests.cs`

**Files Modified (upstream files, kept to a few lines each):**
- `Kavita.Services/KoreaderService.cs` - `SaveProgress()` reads the whole book at 100%, like the Kobo sync does for "Finished". `GetProgress()` sends the last page for a finished book, as it sent one after that, which KOReader can't open

Only exactly 100% counts. With a lower limit Kavita would answer 100% to a KOReader that is at 99%, and KOReader would ask to jump to the end each time the book is opened.

In KOReader's continuous view an EPUB never gets to 100%, because KOReader sends the top of the screen there. Page view, its default, does. Files with 0 pages keep the position, as before.

### Real Progress in Books

**Purpose:** Shows how far the user really is in an EPUB. Kavita's pages of an EPUB are its files, which can be a line or half of the book, so 5% into a book could show as 22%. Over 593 books that was 10 points off on average, and 87 at worst.

**Files Added:**
- `Kavita.Services/Reading/BookProgressService.cs`, `Kavita.API/Services/Reading/IBookProgressService.cs`, `Kavita.Models/DTOs/Progress/BookProgressDto.cs`
- `Kavita.Server/Controllers/BookProgressController.cs` - `GET api/bookprogress`, the books in progress of the logged-in user
- `Kavita.Services.Tests/BookProgressServiceTests.cs`
- `UI/Web`: `book-progress.service.ts`, `book-progress.ts`

**Files Modified (upstream files, kept to a few lines each):**
- `Kavita.Services/KoreaderService.cs` - keeps the percentage KOReader sends, and sends it back
- `Kavita.Services/Extensions/ApplicationServiceExtensions.cs`
- `UI/Web`: `card-config-factory.service.ts`, `cover-image.component.*`, `reading-list-item.component.*`, `book-reader.component.*` - show it. `series-detail`, `volume-detail` and `chapter-detail.component.html` tell the cover what it shows

#### How It Works

1. KOReader's percentage is kept in `config/book-progress.json` with the position it belongs to. **It only counts while the user is still at that position**, so reading on in Kavita, or marking a book as (un)read, ends it without any extra code. Other formats use it as well.
2. Without one, it is the share of the letters before the position. This is cached in memory.
3. The UI loads the books in progress once, and again whenever progress is saved. `BookProgressService.exact()` then turns the pages read into a number that matches, just for showing it.

`PagesRead` itself stays as it is, because it is also the position: Continue Reading, On Deck, the readers and the Kobo sync need it. So the filter on reading progress still counts files.

KOReader asks "Sync to latest location?" unless it gets exactly the percentage it sent, so sending that back also ends this question for books read only there.

A book in progress is never at 100%, because KOReader would take that as the end.

**Known gap:** Kavita has no progress in the first file of a book, so one that is a single file is unread until it is finished.

#### Why Not These Approaches

- **A column for the percentage**: needs a migration, which conflicts with upstream's on every rebase
- **Changing `PagesRead` in the API**: it is the position, see above

### Highlights from KOReader

**Purpose:** Highlights and notes made in KOReader show up in Kavita, in the text of its book reader and under Annotations. KOReader's progress sync leaves them out, and its own export has no positions and only knows fixed services.

**Files Added:**
- `KOReader/kavitahighlights.koplugin/` - the plugin for KOReader, to be copied to its `plugins` directory. `KOReader/test.lua` tests it without KOReader
- `Kavita.Server/Controllers/KoreaderHighlightController.cs` - `PUT api/koreader/{apiKey}/syncs/highlights`
- `Kavita.Services/KoreaderHighlightService.cs`, `Kavita.API/Services/IKoreaderHighlightService.cs`, `Kavita.Models/DTOs/Koreader/KoreaderHighlightsDto.cs`
- `Kavita.Services/Helpers/KoreaderHighlightHelper.cs` - finds a highlight in the text
- `Kavita.Services.Tests`: `KoreaderHighlightServiceTests.cs`, `Helpers/KoreaderHighlightHelperTests.cs`

**Files Modified (upstream files, kept to a few lines each):**
- `Kavita.Services/Kobo/KoboSyncService.cs` - `BuildComment()` and `BuildCommentHtml()` are `internal`, to be used here as well
- `Kavita.Services/Extensions/ApplicationServiceExtensions.cs`

#### How It Works

1. The plugin runs when a book is closed and when the device goes to sleep. It sends what is new, changed or deleted since the last time, with the address and key from KOReader's Progress sync. Without Wi-Fi the book waits until there is some.
2. Kavita looks for the letters of the highlight, starting at KOReader's position, and saves an ordinary annotation. Its reader draws an annotation by looking for the text between two elements, so these and the text have to be the way Kavita reads the book, which is not always KOReader's.
3. The id is `koreader-` and the time the highlight was made, in the field for Kobo ids. **Only annotations with this prefix are ever changed or deleted**, so there is no migration, and Kavita's own highlights are safe.

A highlight whose text is not found, because it was edited in KOReader or is outside of any paragraph, is saved as well, but then only shows in lists. In 147 books from the library, 682 of 683 random passages were drawn exactly.

What was sent is kept in KOReader's settings of that book. If KOReader loses these it loses the highlights with them, and then nothing is taken for deleted. A comment written in Kavita stays until the note itself changes in KOReader.

Test the plugin with `docker run --rm -v $PWD/KOReader:/p -w /p alpine sh -c "apk add -q luajit && luajit test.lua"`.

**Known gaps:** Nothing goes back to KOReader. PDFs are left out, as Kavita has no highlights in them. If the same words come up twice in a paragraph, Kavita's reader marks the first.

#### Why Not These Approaches

- **Sending all highlights every time**: Kavita could not tell a deleted highlight from a book that was opened on a new device, and would undo changes made in Kavita
- **Only sending them to Hardcover**: it knows the page at best, and has no book to show them in. Hardcover's Sync Highlights passes them on from Kavita
