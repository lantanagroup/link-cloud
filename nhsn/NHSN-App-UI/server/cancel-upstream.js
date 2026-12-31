/** Only the connection test is safe to stop partway; the BFF writes to Link during saves. */
const CANCELLABLE_PATH = '/onboarding/tasks/server/test-connection';

function cancelUpstream(proxyReq, req, res) {
  if (!req.originalUrl.split('?')[0].endsWith(CANCELLABLE_PATH)) {
    return;
  }
  res.on('close', () => {
    if (!res.writableFinished) {
      proxyReq.destroy();
    }
  });
}

module.exports = { cancelUpstream };
