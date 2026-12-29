import {NgTemplateOutlet} from '@angular/common';
import {ChangeDetectionStrategy, Component, computed, DestroyRef, inject, OnInit, signal} from '@angular/core';
import {takeUntilDestroyed} from '@angular/core/rxjs-interop';
import {disabled, form, FormField} from '@angular/forms/signals';
import {translate, TranslocoDirective} from '@jsverse/transloco';
import {finalize, Observable, Subject, switchMap} from 'rxjs';
import {TranslocoSlotDirective} from '../../_directives/transloco-slot.directive';
import {watchBackgroundSync} from '../../_helpers/background-sync';
import {
  HardcoverKey,
  HardcoverKeyStatus,
  HardcoverShelfResult,
  HardcoverSync,
  HardcoverSyncSettings
} from '../../_models/hardcover';
import {DefaultValuePipe} from '../../_pipes/default-value.pipe';
import {UtcToLocalTimePipe} from '../../_pipes/utc-to-local-time.pipe';
import {HardcoverService} from '../../_services/hardcover.service';
import {SettingItemComponent} from '../../settings/_components/setting-item/setting-item.component';
import {SettingSwitchComponent} from '../../settings/_components/setting-switch/setting-switch.component';
import {TranslocoInjectComponent} from '../../shared/_components/transloco-inject/transloco-inject.component';
import {ConfirmService} from '../../shared/confirm.service';
import {LoadingComponent} from '../../shared/loading/loading.component';

@Component({
  selector: 'app-manage-hardcover',
  imports: [
    NgTemplateOutlet,
    TranslocoDirective,
    TranslocoInjectComponent,
    TranslocoSlotDirective,
    FormField,
    SettingItemComponent,
    SettingSwitchComponent,
    DefaultValuePipe,
    UtcToLocalTimePipe,
    LoadingComponent
  ],
  templateUrl: './manage-hardcover.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ManageHardcoverComponent implements OnInit {
  private readonly hardcoverService = inject(HardcoverService);
  private readonly confirmService = inject(ConfirmService);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly HardcoverKeyStatus = HardcoverKeyStatus;
  protected readonly HardcoverShelfResult = HardcoverShelfResult;
  /**
   * Opens the form for a new key with the permissions already selected
   */
  protected readonly CreateKeyUrl = 'https://hardcover.app/account/api/keys/new?scope=read:catalog+read:me:content+read:library+write:library+read:journal';

  private readonly formModel = signal({apiKey: ''});
  protected readonly formGroup = form(this.formModel);

  protected readonly key = signal<HardcoverKey | null>(null);
  protected readonly isEditing = signal(false);
  protected readonly busy = signal(false);
  /**
   * The status is about a key that was just entered, not about the saved one
   */
  protected readonly notSaved = signal(false);
  protected readonly canSave = computed(() => this.formModel().apiKey.trim().length > 0 && !this.busy());

  protected readonly sync = signal<HardcoverSync | null>(null);
  private readonly syncModel = signal<HardcoverSyncSettings>({syncRatings: false, syncGenres: false, syncWantToRead: false, syncProgress: false, syncHighlights: false});
  /**
   * Without a key everything can still be turned off
   */
  protected readonly syncForm = form(this.syncModel, path => {
    disabled(path.syncRatings, {when: () => !this.canTurn('syncRatings')});
    disabled(path.syncGenres, {when: () => !this.canTurn('syncGenres')});
    disabled(path.syncWantToRead, {when: () => !this.canTurn('syncWantToRead')});
    disabled(path.syncProgress, {when: () => !this.canTurn('syncProgress')});
    disabled(path.syncHighlights, {when: () => !this.canTurn('syncHighlights')});
  });
  private readonly watchSync$ = new Subject<void>();
  private readonly starting = signal(false);
  protected readonly running = computed(() => this.starting() || !!this.sync()?.isRunning);
  protected readonly isOn = computed(() => Object.values(this.sync()?.settings ?? {}).some(isOn => isOn));
  protected readonly canSync = computed(() => !!this.key()?.hasKey && this.isOn() && !this.running());

  ngOnInit() {
    this.hardcoverService.getKey().pipe(takeUntilDestroyed(this.destroyRef)).subscribe(key => this.key.set(key));
    this.hardcoverService.getSync().pipe(takeUntilDestroyed(this.destroyRef)).subscribe(sync => {
      this.setSync(sync);
      if (sync.isRunning) this.watchSync$.next();
    });

    this.watchSync$.pipe(
      switchMap(() => watchBackgroundSync(() => this.hardcoverService.getSync(), this.sync()).pipe(
        finalize(() => this.starting.set(false))
      )),
      takeUntilDestroyed(this.destroyRef)
    ).subscribe(sync => this.setSync(sync));
  }

  protected saveSyncSettings() {
    this.startSync(this.hardcoverService.updateSyncSettings(this.syncModel()));
  }

  protected syncNow() {
    this.startSync(this.hardcoverService.sync());
  }

  private startSync(request: Observable<HardcoverSync>) {
    this.starting.set(true);
    request.subscribe({
      next: sync => {
        this.setSync(sync);
        // Otherwise nothing runs
        if (sync.isRunning || sync.genreCount > 0 || (this.isOn() && this.key()?.hasKey)) this.watchSync$.next();
        else this.starting.set(false);
      },
      error: () => {
        this.starting.set(false);
        this.setSync(this.sync()!);
      }
    });
  }

  private setSync(sync: HardcoverSync) {
    this.sync.set(sync);
    this.syncModel.set({...sync.settings});
  }

  private canTurn(setting: keyof HardcoverSyncSettings) {
    return !!this.key()?.hasKey || !!this.sync()?.settings[setting];
  }

  protected save() {
    if (!this.canSave()) return;

    this.run(this.hardcoverService.updateKey(this.formModel().apiKey), key => {
      const accepted = key.status === HardcoverKeyStatus.Accepted;
      this.notSaved.set(!accepted);
      if (accepted) this.closeEditor();
    });
  }

  protected check() {
    this.run(this.hardcoverService.checkKey(), () => this.notSaved.set(false));
  }

  protected async remove() {
    if (!await this.confirmService.confirm(translate('manage-hardcover.confirm-remove'))) return;

    this.run(this.hardcoverService.updateKey(''), () => {
      this.notSaved.set(false);
      this.closeEditor();
    });
  }

  private run(request: Observable<HardcoverKey>, done: (key: HardcoverKey) => void) {
    this.busy.set(true);
    request.pipe(finalize(() => this.busy.set(false))).subscribe(key => {
      this.key.set(key);
      done(key);
    });
  }

  private closeEditor() {
    this.formModel.set({apiKey: ''});
    this.isEditing.set(false);
  }
}
