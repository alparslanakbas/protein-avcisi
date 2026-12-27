import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';

/**
 * Instagram profilindeki bağlantı ana sayfayı gösteriyor; oradan gelen, afişteki ürünleri arıyor. Yönlendirme burada,
 * çünkü profildeki bağlantı yalnız telefondan değişiyor. Instagram adresi kendisi etiketlerse "ig" yazıyor.
 */
export const instagramdanGeleniAvaGotur: CanActivateFn = (route) =>
  route.queryParamMap.getAll('utm_source').some((kaynak) => kaynak === 'instagram' || kaynak === 'ig')
    ? inject(Router).createUrlTree(['/haftanin-avi'], { queryParams: route.queryParams })
    : true;
