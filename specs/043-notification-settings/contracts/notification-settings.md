# Contract: Notification settings

Answers are `no-store`. Errors use `{ code, message, errors? }`. A place is the id of a community, a home or the management company.

| Route | Who | Body | Answer |
|---|---|---|---|
| `GET /api/v1/account/notifications` | Signed in | – | 200 `NotificationSettings` |
| `PUT /api/v1/account/notifications` | Signed in | `{ type, placeId, on }` | 200 `{ type, placeId, on }` |
| `PUT /api/v1/payments/alert-preferences?homeId=` | Signed in, a resident of the home | As in spec 006 | As in spec 006. Without `homeId`, the selected home |
| `POST /api/v1/notifications/unsubscribe/check` | Anyone with a link | `{ token }` | 200 `{ type, label, place, on }` |
| `POST /api/v1/notifications/unsubscribe` | Anyone with a link | `{ token }` | 200 `{ type, label, place, on: false }` |
| `POST /api/v1/notifications/unsubscribe/one-click?t=<token>` | Mail apps (RFC 8058) | `List-Unsubscribe=One-Click`, as a form | 200, empty |

```json
{
  "email": "maya@example.com",
  "groups": [
    {
      "audience": "resident",
      "placeId": "aaaaaaaa-0000-0000-0000-000000000001",
      "place": "Willow Bend",
      "items": [
        { "type": "announcements", "placeId": "aaaaaaaa-0000-0000-0000-000000000001", "label": "Announcements", "description": "News from your community.", "on": true }
      ],
      "homes": [
        { "homeId": "bbbbbbbb-0000-0000-0000-000000000001", "address": "12 Lantern Way", "ownerEmail": "maya@example.com", "emailOn": false, "textOn": false, "phone": null }
      ]
    }
  ],
  "alwaysOn": [{ "label": "Violations at your home", "reason": "They ask you to act." }]
}
```

- `audience` is `resident`, `board`, `manager` or `company`. Only resident groups have `homes`.
- A home's failed-payment emails are the type `payment_failed`, with the home's id as `placeId`.

| Refusal | Status |
|---|---|
| The type is always on: `NOTIFICATION_ALWAYS_ON` | 409 |
| No such type: `NOTIFICATION_UNKNOWN` | 404 |
| The caller doesn't have the role for that place now: `FORBIDDEN` | 403 |
| The link isn't one we signed: `UNSUBSCRIBE_LINK_INVALID` | 404 |
| Not signed in: `UNAUTHORIZED` | 401 |

- The link in an email is `<app>/unsubscribe#t=<token>`.
