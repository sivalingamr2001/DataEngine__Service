# DataEngine API - Sample Payloads

## Overview
This document provides sample payloads for all available endpoints in the DataEngine API.

---

## 1. ExecuteQuery GET

**Endpoint:** `GET /api/dynprocess/ExecuteQuery`

**Description:** Executes a query with optional filters, sorting, and pagination using query parameters.

### Example Request
```
GET /api/dynprocess/ExecuteQuery?queryNumber=1&count=10&pageNumber=1&sortField=Id&sortDirection=asc HTTP/1.1
Host: localhost:7272
```

### Query Parameters
- `queryNumber` (required, int): The query ID to execute
- `inputParameters` (optional, JSON string): Input parameters as JSON
- `count` (optional, int, default: 1): Number of records per page
- `pageNumber` (optional, int, default: 1): Current page number
- `includeReferenceLabels` (optional, bool): Include reference labels
- `enableServerSideSorting` (optional, bool): Enable server-side sorting
- `sortField` (optional, string): Field name to sort by
- `sortDirection` (optional, string, "asc"/"desc"): Sort direction
- `enableServerSideFiltering` (optional, bool): Enable server-side filtering
- `filterConditions` (optional, JSON string): Filter conditions
- `fetchTimezone` (optional, string): Timezone for fetching
- `searchText` (optional, string): Search text

### Example Response
```json
[
  {
    "id": 1,
    "name": "John Doe",
    "email": "john@example.com",
    "createdAt": "2025-01-01T10:00:00Z"
  },
  {
    "id": 2,
    "name": "Jane Smith",
    "email": "jane@example.com",
    "createdAt": "2025-01-02T11:30:00Z"
  }
]
```

---

## 2. ExecuteQuery POST

**Endpoint:** `POST /api/dynprocess/ExecuteQuery`

**Description:** Executes a query using a JSON payload body for complex configurations.

### Example Request
```http
POST /api/dynprocess/ExecuteQuery HTTP/1.1
Host: localhost:7272
Content-Type: application/json

{
  "queryNumber": 1,
  "inputParameters": {
    "status": "active",
    "department": "Sales"
  },
  "count": 20,
  "pageNumber": 1,
  "includeReferenceLabels": true,
  "enableServerSideSorting": true,
  "sortField": "createdAt",
  "sortDirection": "desc",
  "enableServerSideFiltering": true,
  "filterConditions": [
    {
      "fieldName": "status",
      "operator": "equals",
      "value": "active"
    },
    {
      "fieldName": "createdAt",
      "operator": "greaterThan",
      "value": "2025-01-01"
    }
  ],
  "fetchTimezone": "UTC",
  "searchText": "john",
  "enableDirectQueryExecution": false
}
```

### Response
```json
[
  {
    "id": 1,
    "name": "John Doe",
    "email": "john@example.com",
    "status": "active",
    "department": "Sales",
    "createdAt": "2025-01-01T10:00:00Z"
  }
]
```

---

## 3. ExecuteQueryWithCount GET

**Endpoint:** `GET /api/dynprocess/ExecuteQueryWithCount`

**Description:** Executes a query and returns both data and total record count using query parameters.

### Example Request
```
GET /api/dynprocess/ExecuteQueryWithCount?queryNumber=1&count=10&pageNumber=1 HTTP/1.1
Host: localhost:7272
```

### Example Response
```json
{
  "data": [
    {
      "id": 1,
      "name": "John Doe",
      "email": "john@example.com"
    },
    {
      "id": 2,
      "name": "Jane Smith",
      "email": "jane@example.com"
    }
  ],
  "totalRecordCount": 150
}
```

---

## 4. ExecuteQueryWithCount POST

**Endpoint:** `POST /api/dynprocess/ExecuteQueryWithCount`

**Description:** Executes a query and returns data with total count using JSON payload.

### Example Request
```http
POST /api/dynprocess/ExecuteQueryWithCount HTTP/1.1
Host: localhost:7272
Content-Type: application/json

{
  "queryNumber": 1,
  "inputParameters": {
    "department": "Engineering"
  },
  "count": 25,
  "pageNumber": 2,
  "includeReferenceLabels": true,
  "enableServerSideSorting": true,
  "sortField": "salary",
  "sortDirection": "desc",
  "enableServerSideFiltering": true,
  "filterConditions": [
    {
      "fieldName": "department",
      "operator": "equals",
      "value": "Engineering"
    }
  ],
  "fetchTimezone": "UTC",
  "searchText": null,
  "enableDirectQueryExecution": false
}
```

### Response
```json
{
  "data": [
    {
      "id": 101,
      "name": "Alice Johnson",
      "email": "alice@example.com",
      "salary": 120000,
      "department": "Engineering"
    },
    {
      "id": 102,
      "name": "Bob Wilson",
      "email": "bob@example.com",
      "salary": 115000,
      "department": "Engineering"
    }
  ],
  "totalRecordCount": 45
}
```

---

## 5. ProcessTransactionAsync

**Endpoint:** `POST /api/dynprocess/ProcessTransactionAsync`

**Description:** Processes a transaction (INSERT, UPDATE, DELETE operations).

### Example Request - INSERT
```http
POST /api/dynprocess/ProcessTransactionAsync HTTP/1.1
Host: localhost:7272
Content-Type: application/json

{
  "operationType": "INSERT",
  "tableName": "Users",
  "values": {
    "name": "New User",
    "email": "newuser@example.com",
    "status": "active",
    "createdAt": "2025-01-15T14:30:00Z"
  }
}
```

### Example Request - UPDATE
```http
POST /api/dynprocess/ProcessTransactionAsync HTTP/1.1
Host: localhost:7272
Content-Type: application/json

{
  "operationType": "UPDATE",
  "tableName": "Users",
  "values": {
    "id": 1,
    "name": "Updated Name",
    "email": "updated@example.com",
    "status": "inactive"
  },
  "whereConditions": [
    {
      "fieldName": "id",
      "operator": "equals",
      "value": "1"
    }
  ]
}
```

### Example Request - DELETE
```http
POST /api/dynprocess/ProcessTransactionAsync HTTP/1.1
Host: localhost:7272
Content-Type: application/json

{
  "operationType": "DELETE",
  "tableName": "Users",
  "whereConditions": [
    {
      "fieldName": "id",
      "operator": "equals",
      "value": "1"
    }
  ]
}
```

### Success Response (INSERT)
```json
{
  "success": true,
  "message": "Transaction completed successfully",
  "affectedRows": 1,
  "data": {
    "id": 151,
    "name": "New User",
    "email": "newuser@example.com",
    "status": "active",
    "createdAt": "2025-01-15T14:30:00Z"
  }
}
```

### Error Response
```json
{
  "success": false,
  "message": "[InvalidOperationException] Unable to process transaction - [SqlValidationException] Invalid SQL: Unexpected keyword",
  "affectedRows": 0,
  "data": null
}
```

---

## Filter Conditions Format

When using `filterConditions`, use the following JSON array format:

```json
[
  {
    "fieldName": "status",
    "operator": "equals",
    "value": "active"
  },
  {
    "fieldName": "salary",
    "operator": "greaterThan",
    "value": "50000"
  },
  {
    "fieldName": "department",
    "operator": "contains",
    "value": "Engineering"
  }
]
```

### Supported Operators
- `equals` - Exact match
- `notEquals` - Not equal to value
- `greaterThan` - Greater than value
- `lessThan` - Less than value
- `greaterThanOrEqual` - Greater than or equal to value
- `lessThanOrEqual` - Less than or equal to value
- `contains` - String contains
- `startsWith` - String starts with
- `endsWith` - String ends with
- `in` - Value is in list
- `between` - Value between range

---

## cURL Examples

### GET Query Example
```bash
curl -X GET "http://localhost:7272/api/dynprocess/ExecuteQuery?queryNumber=1&count=10&pageNumber=1&sortField=Id&sortDirection=asc" \
  -H "Content-Type: application/json"
```

### POST Query Example
```bash
curl -X POST "http://localhost:7272/api/dynprocess/ExecuteQuery" \
  -H "Content-Type: application/json" \
  -d '{
    "queryNumber": 1,
    "inputParameters": {"status": "active"},
    "count": 20,
    "pageNumber": 1
  }'
```

### Transaction Example
```bash
curl -X POST "http://localhost:7272/api/dynprocess/ProcessTransactionAsync" \
  -H "Content-Type: application/json" \
  -d '{
    "operationType": "INSERT",
    "tableName": "Users",
    "values": {
      "name": "New User",
      "email": "newuser@example.com"
    }
  }'
```

---

## Common HTTP Status Codes

| Status Code | Description |
|---|---|
| 200 | Success - Data returned |
| 400 | Bad Request - Invalid parameters or JSON |
| 500 | Internal Server Error - Processing failed |

---

## Error Handling

If you receive a 500 error with nested exception information:
```json
{
  "success": false,
  "message": "[InvalidOperationException] Error message -> InnerException[0]: [SqlValidationException] SQL validation failed",
  "affectedRows": 0
}
```

This indicates:
1. The outer exception type: `InvalidOperationException`
2. The immediate cause: Error message
3. Inner exceptions chain up to 5 levels deep for debugging
