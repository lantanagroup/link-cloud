import {useQuery} from '@tanstack/react-query';
import {useApiClient} from '../api/ApiClientContext';
import {QUERY_KEYS} from '../shared/appConstants';

export function useUserInfo() {
  const api = useApiClient();
  return useQuery({queryKey: [QUERY_KEYS.USER_INFO], queryFn: () => api.getUserInfo(), staleTime: Infinity});
}
