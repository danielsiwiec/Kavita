import {DatePipe} from '@angular/common';
import {ChangeDetectionStrategy, Component, computed, DestroyRef, inject, OnInit, signal} from '@angular/core';
import {takeUntilDestroyed} from '@angular/core/rxjs-interop';
import {disabled, form, FormField} from '@angular/forms/signals';
import {translate, TranslocoDirective} from '@jsverse/transloco';
import {finalize, Observable, Subject, switchMap} from 'rxjs';
import {watchBackgroundSync} from '../../_helpers/background-sync';
import {
  GoodreadsChange,
  GoodreadsChangeKind,
  GoodreadsChanges,
  GoodreadsProfile,
  GoodreadsProfileStatus,
  GoodreadsShelvesResult,
  GoodreadsSync,
  GoodreadsSyncSettings
} from '../../_models/goodreads';
import {DefaultValuePipe} from '../../_pipes/default-value.pipe';
import {UtcToLocalTimePipe} from '../../_pipes/utc-to-local-time.pipe';
import {SAVER, Saver} from '../../_providers/saver.provider';
import {GoodreadsService} from '../../_services/goodreads.service';
import {SettingItemComponent} from '../../settings/_components/setting-item/setting-item.component';
import {SettingSwitchComponent} from '../../settings/_components/setting-switch/setting-switch.component';
import {ConfirmService} from '../../shared/confirm.service';
import {LoadingComponent} from '../../shared/loading/loading.component';

@Component({
  selector: 'app-manage-goodreads',
  imports: [
    DatePipe,
    TranslocoDirective,
    FormField,
    SettingItemComponent,
    SettingSwitchComponent,
    DefaultValuePipe,
    UtcToLocalTimePipe,
    LoadingComponent
  ],
  templateUrl: './manage-goodreads.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ManageGoodreadsComponent implements OnInit {
  private readonly goodreadsService = inject(GoodreadsService);
  private readonly confirmService = inject(ConfirmService);
  private readonly saver = inject<Saver>(SAVER);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly GoodreadsProfileStatus = GoodreadsProfileStatus;
  protected readonly GoodreadsShelvesResult = GoodreadsShelvesResult;
  protected readonly ProfileUrl = 'https://www.goodreads.com/user/show/';
  protected readonly ImportUrl = 'https://www.goodreads.com/review/import';
  private readonly changeKinds: Record<GoodreadsChangeKind, string> = {
    [GoodreadsChangeKind.WantToRead]: 'change-want-to-read',
    [GoodreadsChangeKind.CurrentlyReading]: 'change-currently-reading',
    [GoodreadsChangeKind.Read]: 'change-read',
    [GoodreadsChangeKind.Remove]: 'change-remove'
  };

  private readonly formModel = signal({profile: ''});
  protected readonly formGroup = form(this.formModel);

  protected readonly profile = signal<GoodreadsProfile | null>(null);
  protected readonly isEditing = signal(false);
  protected readonly busy = signal(false);
  /**
   * The status is about a profile that was just entered, not about the saved one
   */
  protected readonly notSaved = signal(false);
  protected readonly canSave = computed(() => this.formModel().profile.trim().length > 0 && !this.busy());

  protected readonly sync = signal<GoodreadsSync | null>(null);
  private readonly syncModel = signal<GoodreadsSyncSettings>({syncRatings: false, syncGenres: false, syncWantToRead: false, syncProgress: false});
  /**
   * Ratings and genres are the same for everyone. The rest is about the shelves of the profile, and can still be turned off without one
   */
  protected readonly syncForm = form(this.syncModel, path => {
    disabled(path.syncWantToRead, {when: () => !this.canTurn('syncWantToRead')});
    disabled(path.syncProgress, {when: () => !this.canTurn('syncProgress')});
  });
  private readonly watchSync$ = new Subject<void>();
  private readonly starting = signal(false);
  protected readonly running = computed(() => this.starting() || !!this.sync()?.isRunning);
  protected readonly hasShelves = computed(() => {
    const settings = this.sync()?.settings;
    return !!this.profile()?.userId && (!!settings?.syncWantToRead || !!settings?.syncProgress);
  });
  protected readonly isOn = computed(() => this.hasShelves() || !!this.sync()?.settings.syncRatings || !!this.sync()?.settings.syncGenres);
  protected readonly canSync = computed(() => this.isOn() && !this.running());

  protected readonly changes = signal<GoodreadsChanges | null>(null);
  /**
   * Goodreads only imports books with an ISBN, and can't remove any that way
   */
  protected readonly importCount = computed(() =>
    this.changes()?.changes.filter(c => c.isbn != null && c.kind !== GoodreadsChangeKind.Remove).length ?? 0);

  ngOnInit() {
    this.goodreadsService.getProfile().pipe(takeUntilDestroyed(this.destroyRef)).subscribe(profile => this.profile.set(profile));
    this.goodreadsService.getSync().pipe(takeUntilDestroyed(this.destroyRef)).subscribe(sync => {
      this.setSync(sync);
      if (sync.isRunning) this.watchSync$.next();
    });
    this.loadChanges();

    this.watchSync$.pipe(
      switchMap(() => watchBackgroundSync(() => this.goodreadsService.getSync(), this.sync()).pipe(
        finalize(() => this.starting.set(false))
      )),
      takeUntilDestroyed(this.destroyRef)
    ).subscribe(sync => {
      this.setSync(sync);
      if (!sync.isRunning) this.loadChanges();
    });
  }

  protected saveSyncSettings() {
    this.startSync(this.goodreadsService.updateSyncSettings(this.syncModel()));
  }

  protected syncNow() {
    this.startSync(this.goodreadsService.sync());
  }

  protected getChangeKey(change: GoodreadsChange) {
    return this.changeKinds[change.kind];
  }

  protected ignore(change: GoodreadsChange) {
    this.goodreadsService.ignore(change).subscribe(changes => this.changes.set(changes));
  }

  protected stopIgnoring() {
    this.goodreadsService.stopIgnoring().subscribe(changes => this.changes.set(changes));
  }

  protected downloadImportFile() {
    this.goodreadsService.getImportFile().subscribe(file => this.saver(file, 'goodreads-import.csv'));
  }

  private loadChanges() {
    this.goodreadsService.getChanges().pipe(takeUntilDestroyed(this.destroyRef)).subscribe(changes => this.changes.set(changes));
  }

  private startSync(request: Observable<GoodreadsSync>) {
    this.starting.set(true);
    request.subscribe({
      next: sync => {
        this.setSync(sync);
        // Otherwise nothing runs
        if (sync.isRunning || sync.genreCount > 0 || this.isOn()) this.watchSync$.next();
        else this.starting.set(false);
      },
      error: () => {
        this.starting.set(false);
        this.setSync(this.sync()!);
      }
    });
  }

  private setSync(sync: GoodreadsSync) {
    this.sync.set(sync);
    this.syncModel.set({...sync.settings});
  }

  private canTurn(setting: keyof GoodreadsSyncSettings) {
    return !!this.profile()?.userId || !!this.sync()?.settings[setting];
  }

  protected save() {
    if (!this.canSave()) return;

    this.run(this.formModel().profile, profile => {
      const accepted = profile.status === GoodreadsProfileStatus.Accepted;
      this.notSaved.set(!accepted);
      if (accepted) this.closeEditor();
    });
  }

  protected async remove() {
    if (!await this.confirmService.confirm(translate('manage-goodreads.confirm-remove'))) return;

    this.run('', () => {
      this.notSaved.set(false);
      this.closeEditor();
    });
  }

  private run(value: string, done: (profile: GoodreadsProfile) => void) {
    this.busy.set(true);
    this.goodreadsService.updateProfile(value).pipe(finalize(() => this.busy.set(false))).subscribe(profile => {
      this.profile.set(profile);
      done(profile);
      this.loadChanges();
    });
  }

  private closeEditor() {
    this.formModel.set({profile: ''});
    this.isEditing.set(false);
  }
}
