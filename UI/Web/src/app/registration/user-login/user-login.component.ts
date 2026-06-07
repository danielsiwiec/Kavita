import {ChangeDetectionStrategy, Component, computed, effect, inject, OnInit, signal} from '@angular/core';
import {ActivatedRoute, Router, RouterLink} from '@angular/router';
import {ToastrService} from '@openng/ngx-toastr';
import {AccountService} from '../../_services/account.service';
import {MemberService} from '../../_services/member.service';
import {NavService} from '../../_services/nav.service';
import {SplashContainerComponent} from '../_components/splash-container/splash-container.component';
import {translate, TranslocoDirective} from "@jsverse/transloco";
import {environment} from "../../../environments/environment";
import {ImageComponent} from "../../shared/image/image.component";
import {OidcPublicConfig} from "../../admin/_models/oidc-config";
import {SettingsService} from "../../admin/settings.service";
import {ValidationErrorsComponent} from "../../shared/_components/validation-errors/validation-errors.component";
import {FormFieldDirective} from "../../_directives/form-field.directive";
import {form, FormField, FormRoot, required} from "@angular/forms/signals";

interface LoginFormModel {
  username: string;
  password: string;
}

@Component({
  selector: 'app-user-login',
  templateUrl: './user-login.component.html',
  styleUrls: ['./user-login.component.scss'],
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [SplashContainerComponent, RouterLink, TranslocoDirective, ImageComponent,
    ValidationErrorsComponent, FormFieldDirective, FormField, FormRoot]
})
export class UserLoginComponent implements OnInit {

  private readonly accountService = inject(AccountService);
  private readonly router = inject(Router);
  private readonly memberService = inject(MemberService);
  private readonly toastr = inject(ToastrService);
  private readonly navService = inject(NavService);
  private readonly route = inject(ActivatedRoute);
  protected readonly settingsService = inject(SettingsService);

  baseUrl = environment.apiUrl.substring(0, environment.apiUrl.indexOf('api'));

  formModel = signal<LoginFormModel>({
    username: '',
    password: '',
  });
  formGroup = form(this.formModel, (path) => {
    required(path.username);
    required(path.password);
    // For login screen, we hide validation
    // maxLength(path.password, 256);
    // minLength(path.password, 6);
  });


  /**
   * Used for first time the page loads to ensure no flashing
   */
  isLoaded = signal(false);
  isSubmitting = signal(false);
  /**
   * undefined until query params are read
   */
  skipAutoLogin = signal<boolean | undefined>(undefined);
  oidcConfig = signal<OidcPublicConfig | undefined>(undefined);
  /**
   * True when the server has authentication disabled (KAVITA_DISABLE_AUTH). The login screen is
   * skipped in favour of auto-login as admin.
   */
  authDisabled = signal(false);
  /**
   * Guards against firing auto-login more than once across effect re-runs.
   */
  private autoLoginTriggered = false;

  /**
   * Display the login form
   */
  showPasswordLogin = computed(() => {
    const loaded = this.isLoaded();
    const config = this.oidcConfig();

    // While auth is disabled we auto-login, so hide the form (unless skipAutoLogin was requested)
    if (this.authDisabled() && !this.skipAutoLogin()) return false;

    return loaded && config && !(config.enabled && config.disablePasswordAuthentication);
  });
  showOidcButton = computed(() => this.oidcConfig()?.enabled ?? false);

  constructor() {
    this.navService.hideNavBar();
    this.navService.hideSideNav();

    effect(() => {
      const skipAutoLogin = this.skipAutoLogin();
      const oidcConfig = this.oidcConfig();

      if (!oidcConfig || !oidcConfig.enabled || skipAutoLogin === undefined) return;

      if (oidcConfig.autoLogin && !skipAutoLogin) {
        window.location.href = this.baseUrl + 'oidc/login';
      }
    });

    effect(() => {
      const user = this.accountService.currentUser();
      if (!user) return;
      this.navService.handleLogin();
    });

    // Auto-login as admin when authentication is disabled server-side (unless skipAutoLogin requested)
    effect(() => {
      const disabled = this.authDisabled();
      const skipAutoLogin = this.skipAutoLogin();
      if (!disabled || skipAutoLogin === undefined || skipAutoLogin) return;
      if (this.autoLoginTriggered || this.accountService.currentUser()) return;

      this.autoLoginTriggered = true;
      this.accountService.autoLogin().subscribe({
        next: () => this.navService.handleLogin(),
        error: () => { this.autoLoginTriggered = false; }
      });
    });
  }

  ngOnInit(): void {
    this.settingsService.getPublicOidcConfig().subscribe(config => {
      this.oidcConfig.set(config);
    });

    this.accountService.isAuthenticationDisabled().subscribe(disabled => {
      this.authDisabled.set(disabled);
    });

    this.memberService.adminExists().subscribe(adminExists => {
      if (!adminExists) {
        this.router.navigateByUrl('registration/register');
        return;
      }

      this.isLoaded.set(true);
    });

    this.route.queryParamMap.subscribe(params => {
      const val = params.get('apiKey');
      if (val != null && val.length > 0) {
        this.login(val);
        return;
      }

      this.skipAutoLogin.set(params.get('skipAutoLogin') === 'true')

      const error = params.get('error');
      if (!error) return;

      // Only show known translation keys, never raw text from the url
      this.toastr.error(translate(error.startsWith('errors.oidc.') ? error : 'errors.oidc.generic'));
    });
  }


  login(apiKey: string = '') {
    const model = {
      ...this.formModel(),
      apiKey
    };

    this.isSubmitting.set(true);
    this.accountService.login(model).subscribe({
      next: () => {
          this.formGroup().reset();
          this.navService.handleLogin()

          this.isSubmitting.set(false);
      },
      error: (err) => {
        this.toastr.error(err.error);
        this.isSubmitting.set(false);
      }
    });
  }
}
