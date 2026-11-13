/** The Handwriting word review page and its deep link to one letter. */
export const WORD_REVIEW_PAGE = '/admin/writing/paper/word-review';

export const wordReviewTaskHref = (attemptId: string) => `${WORD_REVIEW_PAGE}?attempt=${encodeURIComponent(attemptId)}`;
