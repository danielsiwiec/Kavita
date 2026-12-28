import {HttpClient} from '@angular/common/http';
import {inject, Injectable} from '@angular/core';
import {environment} from '../../environments/environment';
import {HardcoverKey, HardcoverSync, HardcoverSyncSettings} from '../_models/hardcover';

@Injectable({
  providedIn: 'root'
})
export class HardcoverService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = environment.apiUrl + 'hardcover/';

  getKey() {
    return this.http.get<HardcoverKey>(this.baseUrl + 'key');
  }

  /**
   * Only saved when Hardcover accepts it. An empty one removes the saved key
   */
  updateKey(apiKey: string) {
    return this.http.post<HardcoverKey>(this.baseUrl + 'key', {apiKey});
  }

  checkKey() {
    return this.http.post<HardcoverKey>(this.baseUrl + 'check-key', {});
  }

  getSync() {
    return this.http.get<HardcoverSync>(this.baseUrl + 'sync');
  }

  /**
   * Starts the sync in the background. When genres are turned off, that puts the original ones back
   */
  updateSyncSettings(settings: HardcoverSyncSettings) {
    return this.http.post<HardcoverSync>(this.baseUrl + 'sync-settings', settings);
  }

  /**
   * Starts in the background and takes a while, see getSync
   */
  sync() {
    return this.http.post<HardcoverSync>(this.baseUrl + 'sync', {});
  }
}
