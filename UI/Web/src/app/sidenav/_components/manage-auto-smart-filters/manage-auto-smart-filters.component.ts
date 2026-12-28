import {ChangeDetectionStrategy, Component, effect, inject, OnInit, output, signal, untracked} from '@angular/core';
import {disabled, form, FormField, max, min, required} from '@angular/forms/signals';
import {translate, TranslocoDirective} from '@jsverse/transloco';
import {finalize, firstValueFrom} from 'rxjs';
import {EnterBlurDirective} from '../../../_directives/enter-blur.directive';
import {FormFieldDirective} from '../../../_directives/form-field.directive';
import {AutoSmartFilters} from '../../../_models/auto-smart-filters';
import {AutoSmartFilterService} from '../../../_services/auto-smart-filter.service';
import {FilterService} from '../../../_services/filter.service';
import {SettingItemComponent} from '../../../settings/_components/setting-item/setting-item.component';
import {SettingSwitchComponent} from '../../../settings/_components/setting-switch/setting-switch.component';
import {ConfirmService} from '../../../shared/confirm.service';

@Component({
  selector: 'app-manage-auto-smart-filters',
  imports: [
    TranslocoDirective,
    FormField,
    FormFieldDirective,
    EnterBlurDirective,
    SettingItemComponent,
    SettingSwitchComponent
  ],
  templateUrl: './manage-auto-smart-filters.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ManageAutoSmartFiltersComponent implements OnInit {
  protected readonly autoSmartFilterService = inject(AutoSmartFilterService);
  private readonly filterService = inject(FilterService);
  private readonly confirmService = inject(ConfirmService);

  /**
   * The smart filters are different now
   */
  readonly changed = output<void>();

  private readonly saving = signal(false);
  private readonly formModel = signal<AutoSmartFilters>({isEnabled: false, count: 10});
  protected readonly formGroup = form(this.formModel, path => {
    disabled(path, {when: () => this.saving()});
    required(path.count);
    min(path.count, 1);
    max(path.count, 50);
  });

  constructor() {
    effect(() => {
      this.autoSmartFilterService.settings();
      untracked(() => this.reset());
    });
  }

  ngOnInit() {
    this.autoSmartFilterService.load();
  }

  protected async save() {
    if (!this.formGroup().valid()) return;

    const settings = {...this.formModel(), count: Math.round(this.formModel().count)};
    this.saving.set(true);
    if (settings.isEnabled && !this.autoSmartFilterService.isEnabled() && !await this.confirmDeletion()) {
      this.saving.set(false);
      this.reset();
      return;
    }

    this.autoSmartFilterService.update(settings).pipe(
      finalize(() => this.saving.set(false))
    ).subscribe({
      next: () => this.changed.emit(),
      error: () => this.reset()
    });
  }

  private async confirmDeletion() {
    const filters = await firstValueFrom(this.filterService.getAllFilters());
    return filters.length === 0
      || await this.confirmService.confirm(translate('manage-auto-smart-filters.confirm-enable', {names: filters.map(f => f.name).join(', ')}));
  }

  private reset() {
    const saved = this.autoSmartFilterService.settings();
    if (saved) this.formModel.set({...saved});
  }
}
