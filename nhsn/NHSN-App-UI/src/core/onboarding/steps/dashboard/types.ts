import type {LEARN_TOPIC} from './constants';

export type LearnTopic = (typeof LEARN_TOPIC)[keyof typeof LEARN_TOPIC];

/** A Learn more dialog's body: translation keys of the paragraphs before and after the expert list, which shows only for experts. */
export interface LearnContent {
  title: string;
  before: readonly string[];
  experts: boolean;
  after: readonly string[];
}
