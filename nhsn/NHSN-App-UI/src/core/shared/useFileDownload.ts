import {useEffect, useRef, useState} from 'react';
import {useNotifications} from '../notifications/NotificationProvider';
import {saveBlob} from './saveBlob';

export interface FileDownload {
  downloading: boolean;
  download: (fetchFile: () => Promise<Blob>, fileName: string, failedMessage: string) => Promise<void>;
}

export function useFileDownload(): FileDownload {
  const {notifyError} = useNotifications();
  const [downloading, setDownloading] = useState(false);
  const inFlight = useRef(false);
  const mounted = useRef(true);

  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);

  const download = async (fetchFile: () => Promise<Blob>, fileName: string, failedMessage: string) => {
    if (inFlight.current) {
      return;
    }
    inFlight.current = true;
    setDownloading(true);
    try {
      saveBlob(await fetchFile(), fileName);
    } catch {
      notifyError(failedMessage);
    } finally {
      inFlight.current = false;
      if (mounted.current) {
        setDownloading(false);
      }
    }
  };

  return {downloading, download};
}
