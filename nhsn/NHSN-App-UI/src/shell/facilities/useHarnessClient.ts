import {useMemo, useState} from "react";
import {useTranslation} from "react-i18next";
import type {ApiClient} from "../../core/api/ApiClient";
import {BffApiClient} from "../../core/api/BffApiClient";
import {MockApiClient} from "../mocks/MockApiClient";
import {TestAuthApiClient} from "../auth/TestAuthApiClient";
import type {TestUserProfile} from "../auth/models";

export type HarnessMode = "mock" | "bff";

function createClient(mode: HarnessMode, profile: TestUserProfile | null): ApiClient | null {
  if (mode === "mock") {
    return new MockApiClient(profile?.facilityId, profile?.facilityName);
  }
  return profile ? new TestAuthApiClient(new BffApiClient("/api"), profile) : null;
}

export function useHarnessClient(mode: HarnessMode, activeProfile: TestUserProfile | null) {
  const {t} = useTranslation("common");
  const [appRevision, setAppRevision] = useState(0);
  const [renameError, setRenameError] = useState<string | null>(null);

  const client = useMemo(() => createClient(mode, activeProfile), [mode, activeProfile]);

  function reloadApp() {
    setAppRevision((revision) => revision + 1);
  }

  async function saveFacilityName(profile: TestUserProfile) {
    try {
      await createClient(mode, profile)?.renameFacility(profile.facilityName);
    } catch {
      setRenameError(t("shell.renameFailed"));
    }
    reloadApp();
  }

  function profileSaved(previous: TestUserProfile | undefined, next: TestUserProfile) {
    setRenameError(null);

    if (previous && next.facilityName) {
      void saveFacilityName(next);
    } else {
      reloadApp();
    }
  }

  return {client, appRevision, renameError, reloadApp, profileSaved};
}
