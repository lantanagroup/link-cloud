import {describe, expect, it, vi} from 'vitest';
import {MockApiClient} from '../mocks/MockApiClient';
import {TestAuthApiClient} from './TestAuthApiClient';
import type {TestUserProfile} from './models';

const profile: TestUserProfile = {
  id: 'p1',
  label: 'Admin',
  email: 'admin@example.invalid',
  name: 'Admin',
  groups: ['FACADMIN'],
  facilityId: '12568',
  facilityName: 'Old Name',
  issuer: 'https://issuer.example.invalid',
  keyId: '',
  privateKeyPem: '',
  lastUsedOn: ''
};

function setup() {
  const inner = new MockApiClient();
  const onRenamed = vi.fn();
  return {inner, onRenamed, client: new TestAuthApiClient(inner, profile, onRenamed)};
}

describe('TestAuthApiClient.renameFacility', () => {
  it('tells the shell the saved name once the rename succeeds', async () => {
    const {inner, onRenamed, client} = setup();
    vi.spyOn(inner, 'renameFacility').mockResolvedValue();

    await client.renameFacility('New Name');

    expect(onRenamed).toHaveBeenCalledWith('New Name');
  });

  it('leaves the profile alone when the rename fails', async () => {
    const {inner, onRenamed, client} = setup();
    vi.spyOn(inner, 'renameFacility').mockRejectedValue(new Error('502'));

    await expect(client.renameFacility('New Name')).rejects.toThrow('502');

    expect(onRenamed).not.toHaveBeenCalled();
  });
});
