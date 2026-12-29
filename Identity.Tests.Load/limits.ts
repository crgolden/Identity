import http, { type RefinedResponse, type ResponseType } from 'k6/http';
import { Counter, Trend } from 'k6/metrics';
import { BAD_REQUEST, OK, RETRY_AFTER, TOO_MANY_REQUESTS } from './http-constants.ts';
import { DISCOVERY_PATH, TOKEN_PATH } from './identityserver-constants.ts';

const settings = JSON.parse(open(__ENV.SETTINGS_FILE));
const othersAtThisAddress = Number(__ENV.OTHER_REQUESTS_PER_MINUTE ?? settings.otherRequestsPerMinute);

const limits = Object.entries({
  credentials: Number(__ENV.CREDENTIAL_REQUESTS_PER_MINUTE),
  requests: Number(__ENV.REQUESTS_PER_MINUTE),
}).map(([name, perMinute]) => ({
  name,
  perMinute,
  fewestAnswered: perMinute - othersAtThisAddress,
  mostAnswered: perMinute * settings.windowsTouched,
}));

const answered = new Counter(settings.metrics.answered);
const refused = new Counter(settings.metrics.refused);
const unexpected = new Counter(settings.metrics.unexpected);
const sentAt = new Trend(settings.metrics.sentAt);

const inScenario = (metric: string, name: string) => `${metric}{scenario:${name}}`;

export const options = {
  ...settings.options,
  scenarios: Object.fromEntries(limits.map(({ name, mostAnswered }) =>
    [name, { ...settings.options.scenarios[name], iterations: mostAnswered + 1 }])),
  thresholds: {
    ...settings.options.thresholds,
    ...Object.fromEntries(limits.map(({ name, fewestAnswered, mostAnswered }) =>
      [inScenario(settings.metrics.answered, name), [`count>=${fewestAnswered}`, `count<=${mostAnswered}`]])),
  },
};

const tally = (response: RefinedResponse<ResponseType>, answeredStatus: number) => {
  const wasAnswered = response.status === answeredStatus;
  const wasRefused = response.status === TOO_MANY_REQUESTS && Boolean(response.headers[RETRY_AFTER]);
  sentAt.add(Date.now());
  answered.add(Number(wasAnswered));
  refused.add(Number(wasRefused));
  unexpected.add(Number(!wasAnswered && !wasRefused));
};

export const askForAToken = () => tally(
  http.post(`${__ENV.SITE_URL}${TOKEN_PATH}`, null, { responseCallback: http.expectedStatuses(BAD_REQUEST, TOO_MANY_REQUESTS) }),
  BAD_REQUEST,
);

export const readDiscovery = () => tally(
  http.get(`${__ENV.SITE_URL}${DISCOVERY_PATH}`, { responseCallback: http.expectedStatuses(OK, TOO_MANY_REQUESTS) }),
  OK,
);

export const handleSummary = ({ metrics }: { metrics: Record<string, { values: Record<string, number> }> }) => {
  const valuesOf = (metric: string, name: string) => metrics[inScenario(metric, name)].values;
  const rows = limits.map(({ name, perMinute, fewestAnswered, mostAnswered }) => {
    const through = valuesOf(settings.metrics.answered, name).count;
    const turnedAway = valuesOf(settings.metrics.refused, name).count;
    const neither = valuesOf(settings.metrics.unexpected, name).count;
    const times = valuesOf(settings.metrics.sentAt, name);
    return {
      limit_name: name,
      requests_per_minute: perMinute,
      sent: through + turnedAway + neither,
      answered: through,
      refused: turnedAway,
      passed: !neither && turnedAway > 0 && through >= fewestAnswered && through <= mostAnswered,
      started_at: new Date(times.min).toISOString(),
      finished_at: new Date(times.max).toISOString(),
    };
  });
  const lines = rows.map((row) =>
    `${row.passed ? 'PASS' : 'FAIL'} ${row.limit_name}: ${row.sent} sent, ${row.answered} answered, ${row.refused} refused, limit ${row.requests_per_minute} a minute`);
  return { stdout: `${lines.join('\n')}\n`, [__ENV.RESULTS_FILE]: JSON.stringify(rows) };
};
