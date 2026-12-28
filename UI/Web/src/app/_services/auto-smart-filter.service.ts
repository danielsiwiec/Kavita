import {HttpClient} from '@angular/common/http';
import {computed, inject, Injectable, signal} from '@angular/core';
import {tap} from 'rxjs';
import {environment} from '../../environments/environment';
import {AutoSmartFilters} from '../_models/auto-smart-filters';

@Injectable({
  providedIn: 'root'
})
export class AutoSmartFilterService {
  private readonly http = inject(HttpClient);
  private readonly url = environment.apiUrl + 'autosmartfilter';

  private readonly loadedSettings = signal<AutoSmartFilters | null>(null);
  readonly settings = this.loadedSettings.asReadonly();
  readonly isEnabled = computed(() => !!this.loadedSettings()?.isEnabled);

  load() {
    this.http.get<AutoSmartFilters>(this.url).subscribe(settings => this.loadedSettings.set(settings));
  }

  /**
   * Turning it on deletes all smart filters of the user
   */
  update(settings: AutoSmartFilters) {
    return this.http.post<AutoSmartFilters>(this.url, settings).pipe(tap(saved => this.loadedSettings.set(saved)));
  }
}
