# A read-only IAM policy for DynamoDB

dbExplorer reads a DynamoDB account: it lists the tables, describes them, and reads items with `Scan`, `Query` or a PartiQL `SELECT`.
It writes (edit, create or delete an item, PartiQL `INSERT`, `UPDATE`, `DELETE`) only on a connection that is not flagged
read-only, and only when you ask. The policies below grant reading only, so the account cannot be changed through the
connection, whatever the app does: a read-only role remains the real barrier. To allow editing, add the statement of
[Allowing edits](#allowing-edits).

Every action and condition key on this page was checked against the AWS documentation on 2026-12-03:

- Actions, resource types and condition keys of DynamoDB (Service Authorization Reference):
  <https://docs.aws.amazon.com/service-authorization/latest/reference/list_amazondynamodb.html>
- Condition keys for fine-grained access (`dynamodb:LeadingKeys`, `dynamodb:Select`, `dynamodb:Attributes`):
  <https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/specifying-conditions.html>
- PartiQL and IAM (`dynamodb:PartiQLSelect`, `dynamodb:FullTableScan`):
  <https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-iam.html>

## What the app calls

| What you do in dbExplorer | API call | IAM action | Resource |
| --- | --- | --- | --- |
| Connect, refresh the navigator | `ListTables` | `dynamodb:ListTables` | `*` (the action has no resource type) |
| Open a table (keys, indexes, item count) | `DescribeTable` | `dynamodb:DescribeTable` | the table |
| Sample 50 items (Structure panel) | `Scan` with `Limit` 50, one call | `dynamodb:Scan` | the table |
| The TTL line of the Structure panel | `DescribeTimeToLive` | `dynamodb:DescribeTimeToLive` | the table |
| Read with a key condition | `Query` | `dynamodb:Query` | the table, or the index read from |
| Read without a key condition | `Scan` | `dynamodb:Scan` | the table, or the index read from |
| Run a `SELECT` in a PartiQL tab, Load more | `ExecuteStatement` | `dynamodb:PartiQLSelect` | the table or index |

A denied `DescribeTimeToLive` is not an error: the Structure panel shows the TTL as `unknown`. A denied `Scan` or `Query`
shows the AWS message in the tab. The stream details of the Structure panel come with `DescribeTable`: they need no further
action. **Sample 50 items** is always a `Scan` of the table, so a policy that grants `Query` and not `Scan` (see below) refuses
it with the AWS message.

The ARN of a table is `arn:${Partition}:dynamodb:${Region}:${Account}:table/${TableName}`, of an index
`arn:${Partition}:dynamodb:${Region}:${Account}:table/${TableName}/index/${IndexName}`. A `Query` or `Scan` on an index is
authorized against the index ARN, so the policies list `table/NAME/index/*` next to the table.

## The policy

Replace the region, the account and the table names (or use `table/*` for every table of the account in that region).

```json
{
  "Version": "2012-10-17",
  "Statement": [
    {
      "Sid": "ListTheTables",
      "Effect": "Allow",
      "Action": "dynamodb:ListTables",
      "Resource": "*"
    },
    {
      "Sid": "DescribeAndReadItems",
      "Effect": "Allow",
      "Action": [
        "dynamodb:DescribeTable",
        "dynamodb:DescribeTimeToLive",
        "dynamodb:Query",
        "dynamodb:Scan",
        "dynamodb:PartiQLSelect"
      ],
      "Resource": [
        "arn:aws:dynamodb:eu-west-3:123456789012:table/orders",
        "arn:aws:dynamodb:eu-west-3:123456789012:table/orders/index/*"
      ]
    }
  ]
}
```

`dynamodb:PartiQLSelect` is needed by the PartiQL tab; without it the document tab still works. On a read-only connection dbExplorer sends only `SELECT`
and `EXISTS(SELECT ...)` statements and never needs `dynamodb:PartiQLInsert`, `dynamodb:PartiQLUpdate` or
`dynamodb:PartiQLDelete`: a role without them is a read-only role. The tab's own check of the statement text is lexical, a
safety net against accidents and not a security boundary: the IAM policy is the boundary. When a policy denies a statement (a
missing action, or the `dynamodb:FullTableScan` condition below), the tab shows the AWS message in the result.

## A stricter variant: no full table scan

There is **no condition key that denies a full `Scan`**. The Service Authorization Reference lists these keys for
`dynamodb:Scan`: `aws:ResourceTag/${TagKey}`, `dynamodb:Attributes`, `dynamodb:ReturnConsumedCapacity`,
`dynamodb:ReturnValues` and `dynamodb:Select`. None of them limits how much of the table is read: `dynamodb:Select` and
`dynamodb:Attributes` restrict which attributes come back, not which items. `dynamodb:LeadingKeys` is not sent with a
`Scan` ("it does not operate on a single partition key value"), and `dynamodb:FullTableScan` exists, but only for
`dynamodb:PartiQLSelect`.

So the supported way to forbid full table scans is to **grant `Query` and not `Scan`**. dbExplorer then still lists,
describes and queries the tables; choosing "Scan" in a tab shows the AWS permission error instead of reading. A table
opens in Scan mode, so with this policy its first read fails on the missing `dynamodb:Scan` permission until you type a
partition key value and press Read.

```json
{
  "Version": "2012-10-17",
  "Statement": [
    {
      "Sid": "ListTheTables",
      "Effect": "Allow",
      "Action": "dynamodb:ListTables",
      "Resource": "*"
    },
    {
      "Sid": "DescribeAndQueryOnly",
      "Effect": "Allow",
      "Action": [
        "dynamodb:DescribeTable",
        "dynamodb:DescribeTimeToLive",
        "dynamodb:Query",
        "dynamodb:PartiQLSelect"
      ],
      "Resource": [
        "arn:aws:dynamodb:eu-west-3:123456789012:table/orders",
        "arn:aws:dynamodb:eu-west-3:123456789012:table/orders/index/*"
      ]
    },
    {
      "Sid": "NoFullTableScanInPartiQL",
      "Effect": "Deny",
      "Action": "dynamodb:PartiQLSelect",
      "Resource": [
        "arn:aws:dynamodb:eu-west-3:123456789012:table/orders",
        "arn:aws:dynamodb:eu-west-3:123456789012:table/orders/index/*"
      ],
      "Condition": { "Bool": { "dynamodb:FullTableScan": "true" } }
    }
  ]
}
```

The last statement follows the AWS example "Allow select statements and deny full table scan statements in PartiQL for
DynamoDB" (ql-iam page above): a PartiQL `SELECT` that would scan the whole table is refused, one with a key condition runs.

To go further, `Query` can be limited to some partition key values with `dynamodb:LeadingKeys`. AWS requires the
`ForAllValues` modifier and recommends a `Null` condition next to it, because a `ForAllValues` condition is true when the
key is absent from the request (see "Example 8" on the fine-grained access page). This narrows what can be read, it is not
needed to stop scans.

## Allowing edits

Editing items needs the read actions above (the editor reads the table description) plus write actions on the **table ARN
only**. Do not list the index ARNs for them: a write never goes through an index, and the app refuses to edit items read
through an index.

| What you do in dbExplorer | API call | IAM action |
| --- | --- | --- |
| Save an edit in the item editor | `UpdateItem` | `dynamodb:UpdateItem` |
| Create or duplicate an item | `PutItem` | `dynamodb:PutItem` |
| Delete an item | `DeleteItem` | `dynamodb:DeleteItem` |
| PartiQL `INSERT` | `ExecuteStatement` | `dynamodb:PartiQLInsert` |
| PartiQL `UPDATE` | `ExecuteStatement` | `dynamodb:PartiQLUpdate` |
| PartiQL `DELETE` | `ExecuteStatement` | `dynamodb:PartiQLDelete` |

```json
{
  "Sid": "EditItems",
  "Effect": "Allow",
  "Action": [
    "dynamodb:PutItem",
    "dynamodb:UpdateItem",
    "dynamodb:DeleteItem",
    "dynamodb:PartiQLInsert",
    "dynamodb:PartiQLUpdate",
    "dynamodb:PartiQLDelete"
  ],
  "Resource": "arn:aws:dynamodb:eu-west-3:123456789012:table/orders"
}
```

Add it to the `Statement` list of a policy above; the PartiQL actions are needed only for PartiQL writes. A denied write
shows "These credentials lack the permission dynamodb:UpdateItem." (the action it needed; for PartiQL, the `PartiQL...`
action and the table). The action names were checked on 2026-12-05 against the ones the app reports in its error texts
(`DynamoDbErrors`); the AWS pages cited at the top remain the reference. Flagging a connection **read-only** in dbExplorer is
a second guard, not a replacement: use a role without these actions for anything that must never be written.

## Assuming a role

A connection can assume an IAM role (a **Role ARN** in the connection dialog, or `role_arn` and `source_profile` in an AWS
profile). The identity the connection signs in with then needs permission to call STS, and the role needs a trust policy
that names that identity. Put the DynamoDB policy above on the **role**, not on the identity.

On the signing-in identity (user, or the profile's role or permission set):

```json
{
  "Sid": "AssumeTheReader",
  "Effect": "Allow",
  "Action": "sts:AssumeRole",
  "Resource": "arn:aws:iam::123456789012:role/orders-reader"
}
```

On the role, the trust policy:

```json
{
  "Version": "2012-10-17",
  "Statement": [
    {
      "Effect": "Allow",
      "Principal": { "AWS": "arn:aws:iam::210987654321:user/jonathan" },
      "Action": "sts:AssumeRole"
    }
  ]
}
```

The session lasts one hour (the AWS default) and the SDK renews it. A refusal shows `The role "..." could not be assumed: ...
Check the role's trust policy and that these credentials may call sts:AssumeRole.` A role that requires MFA
(`mfa_serial` in the profile) is not supported yet, nor is a web identity role.

## Emulators

An endpoint on `127.0.0.1`, `localhost` or `*.localhost.localstack.cloud` (LocalStack) counts as local: no plain-http warning.
DynamoDB Local has no IAM and no STS: the `Local` source ignores policies and refuses a Role ARN. LocalStack serves STS on
its edge URL, so a Role ARN with a custom endpoint is sent there.

## Where the policy goes

Attach it to the identity the connection signs in with: the IAM user of the access keys, or the role of the AWS profile
(for an SSO profile, the permission set). dbExplorer never uses the default credential chain: it is always the profile or
the keys of the connection.
