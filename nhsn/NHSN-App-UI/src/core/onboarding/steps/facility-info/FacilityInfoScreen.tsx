import {useQuery} from '@tanstack/react-query';
import {useApiClient} from '../../../api/ApiClientContext';
import type {UserInfoResponse} from '../../../api/contracts';
import {QUERY_KEYS} from '../../../shared/appConstants';
import {TaskPage} from '../../tasks/TaskPage';
import {FacilityInfoForm} from './FacilityInfoForm';
import {FACILITY_TASK} from './facilityInfo.constants';

/** Facility Details (Step 1, task 1): the facility's time zone and the DMRP acknowledgement. */
export function FacilityInfoScreen({user}: {user: UserInfoResponse}) {
  const api = useApiClient();
  const timezones = useQuery({
    queryKey: [QUERY_KEYS.TIMEZONES],
    queryFn: () => api.getTimezones(),
    staleTime: Infinity
  });
  const plan = useQuery({
    queryKey: [QUERY_KEYS.REPORTING_PLAN],
    queryFn: () => api.getReportingPlan()
  });

  return (
    <TaskPage task={FACILITY_TASK}>
      {({initialValues, rowVersion, reload}) => (
        <FacilityInfoForm
          user={user}
          initialValues={initialValues}
          rowVersion={rowVersion}
          timezones={timezones.data}
          timezonesFailed={timezones.isError}
          plan={plan}
          onReload={() => void reload()}
        />
      )}
    </TaskPage>
  );
}
