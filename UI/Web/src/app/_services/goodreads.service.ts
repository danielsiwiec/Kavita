import {HttpClient} from '@angular/common/http';
import {inject, Injectable} from '@angular/core';
import {environment} from '../../environments/environment';
import {GoodreadsChange, GoodreadsChanges, GoodreadsProfile, GoodreadsSync, GoodreadsSyncSettings} from '../_models/goodreads';

@Injectable({
  providedIn: 'root'
})
export class GoodreadsService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = environment.apiUrl + 'goodreads/';

  getProfile() {
    return this.http.get<GoodreadsProfile>(this.baseUrl + 'profile');
  }

  /**
   * Only saved when its shelves are public. An empty one removes the saved profile
   */
  updateProfile(profile: string) {
    return this.http.post<GoodreadsProfile>(this.baseUrl + 'profile', {profile});
  }

  getSync() {
    return this.http.get<GoodreadsSync>(this.baseUrl + 'sync');
  }

  /**
   * Starts the sync in the background. When genres are turned off, that puts the original ones back
   */
  updateSyncSettings(settings: GoodreadsSyncSettings) {
    return this.http.post<GoodreadsSync>(this.baseUrl + 'sync-settings', settings);
  }

  /**
   * Starts in the background and takes a while, see getSync
   */
  sync() {
    return this.http.post<GoodreadsSync>(this.baseUrl + 'sync', {});
  }

  getChanges() {
    return this.http.get<GoodreadsChanges>(this.baseUrl + 'changes');
  }

  ignore(change: GoodreadsChange) {
    return this.http.post<GoodreadsChanges>(this.baseUrl + 'ignore', {bookId: change.bookId, kind: change.kind});
  }

  stopIgnoring() {
    return this.http.post<GoodreadsChanges>(this.baseUrl + 'stop-ignoring', {});
  }

  getImportFile() {
    return this.http.get(this.baseUrl + 'import-file', {responseType: 'blob'});
  }
}
