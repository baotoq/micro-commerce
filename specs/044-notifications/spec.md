# Notifications

Tells an Account what happened, under the bell and by email. Go with Kratos v3, on PostgreSQL. It exists already; when
Checkout and Payment are services of their own, only the events it listens to change.

## Scenarios

1. A Buyer pays. The bell shows it at once without a reload, and an email arrives.
2. The mail server is down for an hour. The email arrives afterwards, once.
3. A Buyer turns off the payment reminder. It no longer comes by email.
4. The service is down while Orders are paid. Once it is back, every Buyer is told.

## Requirements

- **FR-001**: It MUST tell an Account about these:

  | Event | Email | Can be turned off |
  |-------|-------|-------------------|
  | 5 minutes left to pay | Yes | Yes |
  | Order Paid | Yes | No |
  | Order Cancelled because it wasn't paid | No | |
  | Order Delivered | Yes | Yes |
  | Refund complete | Yes | No |

- **FR-002**: An event MUST lead to at most one Notification and one email.
- **FR-003**: A failure here MUST NOT hold up or undo what it tells about. An email is tried again for 24 hours at most.
- **FR-004**: Emails MUST go only to the verified address of the Account.
- **FR-005**: Notifications and emails MUST NOT contain addresses or phone numbers.
- **FR-006**: An Account MUST see only its own Notifications, newest first, and MAY mark them as read.
- **FR-007**: A reminder MUST NOT be sent once it is too late to act on it.
- **FR-008**: Notifications MUST be deleted after 90 days.
- **FR-009**: In development every email MUST be readable in Mailpit, and none leaves the machine.
