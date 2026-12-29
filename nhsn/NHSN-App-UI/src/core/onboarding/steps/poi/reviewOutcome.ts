import type {CensusReviewAnswer, OnboardingTaskDetail} from '../../../api/contracts';
import {CENSUS_ANSWER, POI_TASK, STALE_PULL_KEY} from './constants';
import {pullKey} from './censusPull';

export type ReviewAnswer = (typeof CENSUS_ANSWER)[keyof typeof CENSUS_ANSWER];

export interface ReviewOutcome {
  valuesKey: string;
  answer: ReviewAnswer;
}

const isReviewAnswer = (answer: CensusReviewAnswer): answer is ReviewAnswer => answer === CENSUS_ANSWER.VALID || answer === CENSUS_ANSWER.DOES_NOT_MATCH;

/** An earlier answer counts only while the BFF still holds it as current for the saved ids and frequency. */
export function initialReviewOutcome(task: OnboardingTaskDetail<typeof POI_TASK>): ReviewOutcome | null {
  const review = task.evidence.censusReview;
  if (!review || !isReviewAnswer(review.answer)) {
    return null;
  }
  return {valuesKey: review.isCurrent ? pullKey(task.values) : STALE_PULL_KEY, answer: review.answer};
}
