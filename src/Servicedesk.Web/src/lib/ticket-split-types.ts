/// Split a received mail off a ticket into a new one (`POST /api/tickets/{id}/split`).
/// `queueId` is the agent's choice — the dialog starts without one.
export type SplitTicketRequest = {
  sourceMailEventId: number;
  newSubject: string;
  queueId: string;
};

export type SplitTicketResponse = {
  newTicketId: string;
  newTicketNumber: number;
  sourceNumber: number;
};
