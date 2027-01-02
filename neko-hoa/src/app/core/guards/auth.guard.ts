import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from '../services/auth.service';

/** Pages that something outside the portal opens, which the person must come back to after signing in (034 US1-S2, 043 FR-010). */
export const RETURN_AFTER_SIGN_IN = /^\/(connect\?|app\/account\/notifications$)/;

export const authGuard: CanActivateFn = (_route, state) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  if (auth.isLoggedIn()) return true;
  return router.createUrlTree(['/login'], RETURN_AFTER_SIGN_IN.test(state.url ?? '') ? { queryParams: { returnUrl: state.url } } : {});
};
