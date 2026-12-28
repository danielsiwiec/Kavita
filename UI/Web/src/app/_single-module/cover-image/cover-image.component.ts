import {ChangeDetectionStrategy, Component, computed, inject, input, output} from '@angular/core';
import {DecimalPipe, DOCUMENT} from "@angular/common";
import {TranslocoDirective} from "@jsverse/transloco";
import {ImageComponent} from "../../shared/image/image.component";
import {NgbProgressbar, NgbTooltip} from "@ng-bootstrap/ng-bootstrap";
import {IHasProgress} from "../../_models/common/i-has-progress";
import {BookProgressService} from "../../_services/book-progress.service";

/**
 * Used for the Series/Volume/Chapter Detail pages
 */
@Component({
  selector: 'app-cover-image',
  imports: [
      TranslocoDirective,
      ImageComponent,
      NgbProgressbar,
      DecimalPipe,
      NgbTooltip
  ],
  templateUrl: './cover-image.component.html',
  styleUrl: './cover-image.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class CoverImageComponent {

  private readonly document = inject(DOCUMENT);
  private readonly bookProgress = inject(BookProgressService);

  coverImage = input.required<string>();
  type = input.required<'series' | 'volume' | 'chapter'>();
  entity = input.required<IHasProgress & {id: number}>();
  continueTitle = input<string>('');
  readonly read = output();

  protected readonly progress = computed(() => this.bookProgress.exact(this.type(), this.entity().id, this.entity()));

  mobileSeriesImgBackground = getComputedStyle(this.document.documentElement)
    .getPropertyValue('--mobile-series-img-background').trim();

}
